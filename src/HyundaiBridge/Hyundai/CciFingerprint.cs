using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace HyundaiBridge.Hyundai;

// OneApp EU auth protocol and independent vector:
// https://github.com/Hyundai-Kia-Connect/hyundai_kia_connect_api/commit/97668164cf9a61ca1f351178797ff9159d05960c
internal static class CciFingerprint
{
    private const string Identity = "com.hyundai.oneapp.euHyundaiEU1.4.0android";

    internal static string Compute(string timestamp, string body)
    {
        var compact = string.Concat(body.Where(c => c is not (' ' or '\t' or '\n' or '\r' or '\f' or '\v')));
        var key = Encoding.UTF8.GetBytes(Identity + "OsZDfDuCyVXyfqjCoA2JbX2MrLpGwNBC");
        var message = Encoding.UTF8.GetBytes(Identity + "14" + timestamp + compact);
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, message));
    }

    internal static void Sign(HttpRequestMessage request, DateTimeOffset now, string body)
    {
        var timestamp = now.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        var device = request.Headers.GetValues("client-device-id").Single();
        var headers = new Dictionary<string, string>
        {
            ["client-name"] = "HyundaiEU", ["client-version"] = "1.4.0",
            ["client-os-code"] = "android", ["client-os-version"] = "14",
            ["client-device-model"] = "SM-S918B", ["client-notification-provider-type"] = "FCM",
            ["User-Agent"] = "okhttp/4.12.0", ["Accept"] = "*/*",
            ["App-Request-Id"] = Guid.NewGuid().ToString("N")[..24].ToUpperInvariant() + "_" + device.Replace("-", "") + "_AOS",
            ["X-Brand"] = "Hyundai", ["X-Region"] = "eu",
            ["X-Timestamp"] = timestamp, ["X-Fingerprint"] = Compute(timestamp, body)
        };
        foreach (var (name, value) in headers)
        {
            request.Headers.Remove(name);
            request.Headers.TryAddWithoutValidation(name, value);
        }
    }
}
