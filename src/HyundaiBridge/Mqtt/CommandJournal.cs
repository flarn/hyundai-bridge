using System.Text.Json;
using HyundaiBridge.Domain;

namespace HyundaiBridge.Mqtt;

internal sealed record StoredCommand(string VehicleId, string Fingerprint, CommandResult Result, bool InProgress);
internal sealed class JournalData
{
    public required int Version { get; set; }
    public required Dictionary<Guid, StoredCommand> Commands { get; set; }
    public Queue<Guid>? TerminalOrder { get; set; }
    public required Dictionary<string, DateTimeOffset> RefreshNotBefore { get; set; }
}

// One bridge process owns this directory. Save the operation marker before a
// control can reach the adapter, so restart/redelivery cannot execute it again.
internal sealed class CommandJournal(string directory)
{
    private const UnixFileMode OwnerDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private string Path => System.IO.Path.Combine(directory, "commands.json");
    internal JournalData Data { get; private set; } = new() { Version = 2, TerminalOrder = new(), Commands = [], RefreshNotBefore = [] };

    internal async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows()) throw new IOException("Private bridge storage requires macOS or Linux");
        Directory.CreateDirectory(directory, OwnerDirectory);
        File.SetUnixFileMode(directory, OwnerDirectory);
        if (!File.Exists(Path)) return;
        File.SetUnixFileMode(Path, OwnerFile);
        await using var stream = File.OpenRead(Path);
        try
        {
            Data = await JsonSerializer.DeserializeAsync<JournalData>(stream, cancellationToken: cancellationToken)
                ?? throw new JsonException();
            if (Data.Version is not (1 or 2) || Data.Commands is null || Data.RefreshNotBefore is null ||
                Data.Commands.Any(x => x.Key == Guid.Empty || x.Value is null || x.Value.Result is null ||
                    x.Value.Result.CommandId != x.Key || !Contract.ValidId(x.Value.VehicleId) ||
                    x.Value.Fingerprint is not { Length: 64 } || !Contract.Commands.Contains(x.Value.Result.Command) ||
                    x.Value.Result.Status is not ("accepted" or "completed" or "failed")))
                throw new JsonException();
            var terminal = Data.Commands.Where(x => !x.Value.InProgress).Select(x => x.Key).ToArray();
            if (Data.Version == 1)
            {
                // Older files only preserve JSON property order, our best available baseline.
                Data.TerminalOrder = new(terminal);
                Data.Version = 2;
            }
            else if (Data.TerminalOrder is null || Data.TerminalOrder.Count != terminal.Length ||
                !terminal.ToHashSet().SetEquals(Data.TerminalOrder))
                throw new JsonException();
        }
        catch (JsonException)
        {
            throw new IOException("Invalid command journal; refusing controls to avoid duplicate execution");
        }
        foreach (var (id, command) in Data.Commands.ToArray())
            if (command.InProgress)
                Complete(command with
                {
                    Result = command.Result with
                    { Status = "failed", Message = "Bridge restarted during command; outcome is unknown" }
                });
        await SaveAsync(cancellationToken);
    }

    internal void Complete(StoredCommand command)
    {
        var id = command.Result.CommandId;
        Data.Commands[id] = command with { InProgress = false };
        var order = Data.TerminalOrder!;
        order.Enqueue(id);
        while (order.Count > 2048)
            Data.Commands.Remove(order.Dequeue());
    }

    internal async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows()) throw new IOException("Private bridge storage requires macOS or Linux");
        var temporary = System.IO.Path.Combine(directory, $".commands-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous,
                UnixCreateMode = OwnerFile
            }))
            {
                await JsonSerializer.SerializeAsync(stream, Data, cancellationToken: cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, Path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
