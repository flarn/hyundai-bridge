using System.Text.Json;
using System.Net;
using System.Text;
using HyundaiBridge.Domain;
using HyundaiBridge.Hyundai;
using Xunit;

namespace HyundaiBridge.Tests;

public sealed class VehicleStateTests
{
    internal static VehicleMetadata Vehicle => new("vehicle-a", "SANITIZED-VIN", "My Hyundai", "Hyundai", VehicleCapabilities.None);
    internal const string Payload = """
        {"lastUpdateTime":"1791376200000","state":{"Vehicle":{
          "Date":"20261007180000.000","Offset":2,
          "Drivetrain":{"Odometer":12345,"FuelSystem":{"DTE":{"Total":300,"Unit":1}}},
          "Green":{"BatteryManagement":{"BatteryRemain":{"Ratio":73}},
            "ChargingInformation":{"ConnectorFastening":{"State":1},"Charging":{"RemainTime":25},"TargetSoC":{"Standard":80,"Quick":90}}},
          "Cabin":{"HVAC":{"Row1":{"Driver":{"Temperature":{"Value":21,"Unit":0}}},"OutsideTemperature":{"Value":46.4,"Unit":1}},
            "Door":{"Row1":{"Driver":{"Lock":0},"Passenger":{"Lock":0}},"Row2":{"Left":{"Lock":0},"Right":{"Lock":0}}}},
          "Location":{"GeoCoord":{"Latitude":0,"Longitude":0}}
        }}}
        """;

    [Fact]
    public void Ccs2ValuesMapWithUnitsAndSeparateObservationTimes()
    {
        using var document = JsonDocument.Parse(Payload);
        var now = DateTimeOffset.Parse("2026-10-07T19:00:00Z");
        var state = VehicleStateParser.Parse(document.RootElement, Vehicle, now);
        Assert.Equal(73, state.BatteryPercent);
        Assert.Equal(300, state.EstimatedRangeKm);
        Assert.Equal(12345, state.OdometerKm);
        Assert.True(state.IsCharging); Assert.True(state.IsPluggedIn); Assert.True(state.IsLocked);
        Assert.Equal(80, state.AcChargeLimitPercent); Assert.Equal(90, state.DcChargeLimitPercent);
        Assert.Equal(21, state.TargetTemperatureCelsius);
        Assert.Equal(8, state.OutsideTemperatureCelsius!.Value, 6);
        Assert.Null(state.CabinTemperatureCelsius); Assert.Null(state.IsClimateOn);
        Assert.Equal(0, state.Latitude); Assert.Equal(0, state.Longitude);
        Assert.Equal(DateTimeOffset.Parse("2026-10-07T16:00:00Z"), state.VehicleUpdatedAt);
        Assert.Equal(now, state.BridgeUpdatedAt);
    }

    [Fact]
    public void MissingAndSentinelValuesDoNotInventState()
    {
        using var document = JsonDocument.Parse("""
            {"state":{"Vehicle":{"Green":{"BatteryManagement":{"BatteryRemain":{"Ratio":255}}},
             "Cabin":{"Door":{"Row1":{"Driver":{"Lock":0}}}},"Location":{"GeoCoord":{"Latitude":91,"Longitude":18}}}}}
            """);
        var state = VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow);
        Assert.Null(state.BatteryPercent); Assert.Null(state.IsLocked); Assert.Null(state.IsCharging);
        Assert.Null(state.VehicleUpdatedAt); Assert.Null(state.Latitude); Assert.Null(state.Longitude);
        Assert.Null(state.AuxiliaryBatteryPercent); Assert.Null(state.IsFrontLeftDoorOpen);
        Assert.Null(state.IsTrunkOpen); Assert.Null(state.IsHoodOpen);
        Assert.Null(state.IsChargePortOpen); Assert.Null(state.IsSunroofOpen);
        Assert.Null(state.ChargingPowerKw); Assert.Null(state.RemainingChargeTimeMinutes);
    }

    [Fact]
    public void AuxiliaryBatteryAndEachOpeningMapIndependentlyIntoTheContract()
    {
        using var document = JsonDocument.Parse("""
            {"state":{"Vehicle":{"Electronics":{"Battery":{"Level":83}},
             "Cabin":{"Door":{"Row1":{"Driver":{"Open":1},"Passenger":{"Open":0}},
              "Row2":{"Left":{"Open":0},"Right":{"Open":1}}}},
             "Body":{"Trunk":{"Open":1},"Hood":{"Open":0}}}}}
            """);
        var state = VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow);
        Assert.Equal(83, state.AuxiliaryBatteryPercent);
        Assert.True(state.IsFrontLeftDoorOpen); Assert.False(state.IsFrontRightDoorOpen);
        Assert.False(state.IsRearLeftDoorOpen); Assert.True(state.IsRearRightDoorOpen);
        Assert.True(state.IsTrunkOpen); Assert.False(state.IsHoodOpen);
        using var normalized = JsonDocument.Parse(HyundaiBridge.Mqtt.Contract.Serialize(state));
        Assert.Equal(83, normalized.RootElement.GetProperty("auxiliaryBatteryPercent").GetInt32());
        Assert.True(normalized.RootElement.GetProperty("isFrontLeftDoorOpen").GetBoolean());
        Assert.False(normalized.RootElement.GetProperty("isHoodOpen").GetBoolean());
    }

    [Fact]
    public void UnsupportedAuxiliaryBatteryAndOpeningValuesStayUnknown()
    {
        using var document = JsonDocument.Parse("""
            {"state":{"Vehicle":{"Electronics":{"Battery":{"Level":255}},
             "Cabin":{"Door":{"Row1":{"Driver":{"Open":2},"Passenger":{"Open":1}}}},
             "Body":{"Trunk":{"Open":null},"Hood":{"Open":"unknown"}}}}}
            """);
        var state = VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow);
        Assert.Null(state.AuxiliaryBatteryPercent); Assert.Null(state.IsFrontLeftDoorOpen);
        Assert.True(state.IsFrontRightDoorOpen); Assert.Null(state.IsRearLeftDoorOpen);
        Assert.Null(state.IsTrunkOpen); Assert.Null(state.IsHoodOpen);
        Assert.Throws<FormatException>(() => HyundaiBridge.Mqtt.Contract.ValidateState(state with { AuxiliaryBatteryPercent = 101 }));
    }

    [Theory]
    [InlineData(80.5, 80)]
    [InlineData(79.9, 79)]
    [InlineData(100, 100)]
    public void FractionalSocUsesWholePercentageWithoutRoundingUp(double ratio, int expected)
    {
        using var document = JsonDocument.Parse(Payload.Replace("\"Ratio\":73", "\"Ratio\":" + ratio.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(expected, VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow).BatteryPercent);
    }

    [Theory]
    [InlineData(1, 300)]
    [InlineData(2, 482.8032)]
    [InlineData(3, 482.8032)]
    public void RangeUsesDeclaredUnit(int unit, double expected)
    {
        using var document = JsonDocument.Parse(Payload.Replace("\"Total\":300,\"Unit\":1", "\"Total\":300,\"Unit\":" + unit));
        Assert.Equal(expected, VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow).EstimatedRangeKm!.Value, 6);
    }

    [Fact]
    public void UnknownRangeUnitDoesNotInventKilometers()
    {
        using var document = JsonDocument.Parse(Payload.Replace("\"Total\":300,\"Unit\":1", "\"Total\":300,\"Unit\":255"));
        Assert.Null(VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow).EstimatedRangeKm);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(255, null)]
    public void ChargePortUsesVerifiedStates(int code, bool? expected)
    {
        using var document = JsonDocument.Parse("{\"state\":{\"Vehicle\":{\"Green\":{\"ChargingDoor\":{\"State\":" + code + "}}}}}");
        Assert.Equal(expected, VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow).IsChargePortOpen);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, null)]
    public void SunroofUsesOnlyVerifiedOpenCodes(int code, bool? expected)
    {
        using var document = JsonDocument.Parse("{\"state\":{\"Vehicle\":{\"Body\":{\"Sunroof\":{\"Glass\":{\"Open\":" + code + "}}}}}}");
        Assert.Equal(expected, VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow).IsSunroofOpen);
    }

    [Theory]
    [InlineData(58.7, 25)]
    [InlineData(0, 0)]
    [InlineData(-1, -1)]
    public void ChargingMeasurementsKeepUnitsAndRejectSentinels(double power, double minutes)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new { state = new { Vehicle = new {
            Green = new { Electric = new { SmartGrid = new { RealTimePower = power } },
                ChargingInformation = new { Charging = new { RemainTime = minutes } } }
        } } });
        using var document = JsonDocument.Parse(json);
        var state = VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow);
        Assert.Equal(power >= 0 ? power : (double?)null, state.ChargingPowerKw);
        Assert.Equal(minutes >= 0 ? minutes : (double?)null, state.RemainingChargeTimeMinutes);
        using var normalized = JsonDocument.Parse(HyundaiBridge.Mqtt.Contract.Serialize(state));
        if (power >= 0) Assert.Equal(power, normalized.RootElement.GetProperty("chargingPowerKw").GetDouble());
        else Assert.Equal(JsonValueKind.Null, normalized.RootElement.GetProperty("chargingPowerKw").ValueKind);
        Assert.Throws<FormatException>(() => HyundaiBridge.Mqtt.Contract.ValidateState(state with { ChargingPowerKw = -1 }));
        Assert.Throws<FormatException>(() => HyundaiBridge.Mqtt.Contract.ValidateState(state with { RemainingChargeTimeMinutes = -1 }));
    }

    [Fact]
    public void RequestedDrivingMeasurementsMapWithoutInventingClimateOrBatteryHealth()
    {
        using var document = JsonDocument.Parse("""
            {"state":{"Vehicle":{
             "Chassis":{"Axle":{"Tire":{"PressureUnit":2,"PressureLow":1},
              "Row1":{"Left":{"Tire":{"Pressure":30}},"Right":{"Tire":{"Pressure":31}}},
              "Row2":{"Left":{"Tire":{"Pressure":29}},"Right":{"Tire":{"Pressure":28}}}}},
             "Green":{"BatteryManagement":{"BatteryRemain":{"Value":272872.8,"Unit":"kJ"},
              "Temperature":{"Min":{"Raw":9,"Decimal":9.6},"Max":{"Raw":10,"Decimal":10.2}}}},
             "Cabin":{"HVAC":{"Row1":{"Driver":{"Blower":{"SpeedLevel":3},"Temperature":{"Value":"22.0","Unit":0}}}},
              "Window":{"Row1":{"Driver":{"Open":1},"Passenger":{"Open":0}},"Row2":{"Left":{"Open":0},"Right":{"Open":1}}}}
            }}}
            """);
        var state = VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow);
        Assert.Equal(3, state.FrontLeftTirePressureBar);
        Assert.Equal(3.1, state.FrontRightTirePressureBar!.Value, 6);
        Assert.Equal(2.9, state.RearLeftTirePressureBar!.Value, 6);
        Assert.Equal(2.8, state.RearRightTirePressureBar!.Value, 6);
        Assert.True(state.IsTirePressureLow); Assert.True(state.IsCabinFanOn);
        Assert.Equal(22, state.TargetTemperatureCelsius);
        Assert.Null(state.CabinTemperatureCelsius); Assert.Null(state.IsClimateOn);
        Assert.Equal(9, state.BatteryMinTemperatureCelsius); Assert.Equal(10, state.BatteryMaxTemperatureCelsius);
        Assert.Equal(75.798, state.BatteryEnergyKwh!.Value, 6);
        Assert.True(state.IsFrontLeftWindowOpen); Assert.False(state.IsFrontRightWindowOpen);
        Assert.False(state.IsRearLeftWindowOpen); Assert.True(state.IsRearRightWindowOpen);
        using var normalized = JsonDocument.Parse(HyundaiBridge.Mqtt.Contract.Serialize(state));
        Assert.Equal(75.798, normalized.RootElement.GetProperty("batteryEnergyKwh").GetDouble(), 6);
        Assert.True(normalized.RootElement.GetProperty("isCabinFanOn").GetBoolean());
    }

    [Theory]
    [InlineData(0, 38, 2.6200077702)]
    [InlineData(1, 60, 3.0)]
    [InlineData(2, 30, 3.0)]
    [InlineData(2, 0, 0.0)]
    [InlineData(2, 255, null)]
    [InlineData(2, -1, null)]
    [InlineData(255, 30, null)]
    public void TirePressureRespectsScaleAndNoReadingSentinel(int unit, double raw, double? expected)
    {
        var json = JsonSerializer.Serialize(new { state = new { Vehicle = new { Chassis = new { Axle = new {
            Tire = new { PressureUnit = unit }, Row1 = new { Left = new { Tire = new { Pressure = raw } } }
        } } } } });
        using var document = JsonDocument.Parse(json);
        var actual = VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow).FrontLeftTirePressureBar;
        if (expected is null) Assert.Null(actual);
        else Assert.Equal(expected.Value, actual!.Value, 8);
    }

    [Theory]
    [InlineData("{\"Version\":1}")]
    [InlineData("{\"Cabin\":{\"HVAC\":{\"Row1\":{\"Driver\":{\"Blower\":{\"SpeedLevel\":-1}}}},\"Window\":{\"Row1\":{\"Driver\":{\"Open\":255}}}},\"Green\":{\"BatteryManagement\":{\"BatteryRemain\":{\"Value\":100,\"Unit\":\"unknown\"}}}}")]
    public void MissingUnsupportedDrivingMeasurementsRemainUnknown(string vehicleJson)
    {
        using var document = JsonDocument.Parse("{\"state\":{\"Vehicle\":" + vehicleJson + "}}");
        var state = VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow);
        Assert.Null(state.FrontLeftTirePressureBar); Assert.Null(state.IsTirePressureLow);
        Assert.Null(state.BatteryEnergyKwh); Assert.Null(state.BatteryMinTemperatureCelsius);
        Assert.Null(state.BatteryMaxTemperatureCelsius); Assert.Null(state.IsCabinFanOn);
        Assert.Null(state.IsFrontLeftWindowOpen);
        Assert.Throws<FormatException>(() => HyundaiBridge.Mqtt.Contract.ValidateState(state with { BatteryEnergyKwh = -1 }));
        Assert.Throws<FormatException>(() => HyundaiBridge.Mqtt.Contract.ValidateState(state with { FrontLeftTirePressureBar = -1 }));
    }

    [Theory]
    [InlineData(1, 5, true, true)]
    [InlineData(0, 0, false, false)]
    [InlineData(2, 5, null, true)]
    [InlineData(255, -1, null, null)]
    public void RemoteClimateAndFanLevelUseIndependentObservedFields(int remoteCode, int fanLevel, bool? climateOn, bool? fanOn)
    {
        var json = JsonSerializer.Serialize(new { state = new { Vehicle = new {
            Green = new { Electric = new { Climate = new { RemoteClimateDetails = remoteCode } } },
            Cabin = new { HVAC = new { Row1 = new { Driver = new {
                Temperature = new { Value = remoteCode == 0 ? "OFF" : "24.0", Unit = 0 },
                Blower = new { SpeedLevel = fanLevel }
            } } } }
        } } });
        using var document = JsonDocument.Parse(json);
        var state = VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow);
        Assert.Equal(climateOn, state.IsClimateOn); Assert.Equal(fanOn, state.IsCabinFanOn);
        Assert.Equal(fanLevel >= 0 ? fanLevel : (int?)null, state.CabinFanSpeedLevel);
        Assert.Equal(remoteCode == 0 ? null : (double?)24, state.TargetTemperatureCelsius);
        Assert.Null(state.CabinTemperatureCelsius);
        using var normalized = JsonDocument.Parse(HyundaiBridge.Mqtt.Contract.Serialize(state));
        if (climateOn is not null) Assert.Equal(climateOn, normalized.RootElement.GetProperty("isClimateOn").GetBoolean());
        else Assert.Equal(JsonValueKind.Null, normalized.RootElement.GetProperty("isClimateOn").ValueKind);
        Assert.Throws<FormatException>(() => HyundaiBridge.Mqtt.Contract.ValidateState(state with { CabinFanSpeedLevel = -1 }));
    }

    [Fact]
    public void FractionalFanLevelAndMissingRemoteClimateStayUnknown()
    {
        using var document = JsonDocument.Parse("""
            {"state":{"Vehicle":{"Cabin":{"HVAC":{"Row1":{"Driver":{"Blower":{"SpeedLevel":2.5}}}}}}}}
            """);
        var state = VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow);
        Assert.Null(state.CabinFanSpeedLevel); Assert.Null(state.IsCabinFanOn); Assert.Null(state.IsClimateOn);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"state\":{\"Vehicle\":{}}}")]
    public void ChangedEnvelopeIsAnError(string json)
    {
        using var document = JsonDocument.Parse(json);
        Assert.Throws<HyundaiException>(() => VehicleStateParser.Parse(document.RootElement, Vehicle, DateTimeOffset.UtcNow));
    }

    private static string CcsToken => "header." + Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"uid\":\"user-secret\"}")).TrimEnd('=') + ".signature";

    [Fact]
    public async Task CachedStatusUsesCcsHeadersAndReusesTokenWithoutRediscoveryOrWake()
    {
        using var fixture = new Fixture();
        using var tokens = JsonDocument.Parse(AuthenticationTests.Tokens);
        await fixture.Store.SaveAsync(HyundaiSession.Parse(tokens.RootElement, Fixture.AccountHash,
            "01234567-89ab-cdef-0123-456789abcdef", fixture.Clock.Now), CancellationToken.None);
        fixture.Http.Enqueue(request =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/auth/v1/token-exchange", request.RequestUri!.AbsolutePath);
            Assert.True(request.Headers.Contains("X-Fingerprint"));
            Assert.Equal("?serviceType=CCS", request.RequestUri.Query);
            return AuthenticationTests.Response(JsonSerializer.Serialize(new { accessToken = CcsToken, expiresTime = 86400 }));
        });
        for (var i = 0; i < 2; i++)
        {
            fixture.Http.Enqueue(request =>
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("gspa-ccs-eu.hyundai.com", request.RequestUri!.Host);
                Assert.Equal("/gspa/v1/status/vehicles/vehicle-a/stored-status", request.RequestUri.AbsolutePath);
                Assert.Equal(CcsToken, request.Headers.Authorization!.Parameter);
                var id = request.Headers.GetValues("X-Request-Id").Single();
                Assert.Equal(new GspaStamp().Compute(id, fixture.Clock.Now.ToUnixTimeSeconds(), "user-secret"), request.Headers.GetValues("X-Stamp").Single());
                return AuthenticationTests.Response("{\"metaInfo\":{\"retCode\":\"S\"},\"data\":" + Payload + "}");
            });
            fixture.Http.Enqueue(request =>
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("/gspa/v1/location/vehicles/vehicle-a/stored-status", request.RequestUri!.AbsolutePath);
                Assert.Equal(CcsToken, request.Headers.Authorization!.Parameter);
                Assert.False(request.Headers.Contains("AuthorizationCCSP"));
                var id = request.Headers.GetValues("X-Request-Id").Single();
                Assert.Equal(new GspaStamp().Compute(id, fixture.Clock.Now.ToUnixTimeSeconds(), "user-secret"), request.Headers.GetValues("X-Stamp").Single());
                return AuthenticationTests.Response("""{"metaInfo":{"retCode":"S"},"data":{"coord":{"lat":12.5,"lon":34.5},"time":"20261006110000"}}""");
            });
        }
        using var client = fixture.Client();
        await client.GetStateAsync(Vehicle, CancellationToken.None);
        fixture.Clock.Now += TimeSpan.FromMinutes(10);
        var state = await client.GetStateAsync(Vehicle, CancellationToken.None);
        Assert.Equal(73, state.BatteryPercent);
        Assert.Equal(12.5, state.Latitude); Assert.Equal(34.5, state.Longitude);
        Assert.Equal(5, fixture.Http.RequestCount);
        Assert.Equal(0, fixture.Http.Remaining);
        Assert.DoesNotContain("user-secret", string.Join('\n', fixture.Log.Messages));
    }

    [Fact]
    public async Task Status401RenewsOnceAndNeverLoopsOrLogsResponseSecrets()
    {
        using var fixture = new Fixture();
        using var tokens = JsonDocument.Parse(AuthenticationTests.Tokens);
        await fixture.Store.SaveAsync(HyundaiSession.Parse(tokens.RootElement, Fixture.AccountHash,
            "01234567-89ab-cdef-0123-456789abcdef", fixture.Clock.Now), CancellationToken.None);
        var exchange = JsonSerializer.Serialize(new { accessToken = CcsToken, expiresTime = 86400 });
        fixture.Http.Enqueue(_ => AuthenticationTests.Response(exchange));
        fixture.Http.Enqueue(_ => AuthenticationTests.Response("upstream-secret", HttpStatusCode.Unauthorized));
        fixture.Http.Enqueue(_ => AuthenticationTests.Response(AuthenticationTests.Tokens));
        fixture.Http.Enqueue(_ => AuthenticationTests.Response(exchange));
        fixture.Http.Enqueue(_ => AuthenticationTests.Response("upstream-secret", HttpStatusCode.Unauthorized));
        using var client = fixture.Client();
        var error = await Assert.ThrowsAsync<HyundaiException>(() => client.GetStateAsync(Vehicle, CancellationToken.None));
        Assert.Equal(401, error.StatusCode);
        Assert.Equal(5, fixture.Http.RequestCount);
        Assert.DoesNotContain("upstream-secret", error.Message);
        Assert.DoesNotContain("upstream-secret", string.Join('\n', fixture.Log.Messages));
    }

    [Theory]
    [InlineData("{\"coord\":{\"lat\":0,\"lon\":0}}", 0.0, 0.0)]
    [InlineData("{\"coord\":{\"lat\":\"-45.5\",\"lon\":\"120.5\"}}", -45.5, 120.5)]
    [InlineData("{\"coord\":{\"lat\":91,\"lon\":10}}", null, null)]
    [InlineData("{\"coord\":{\"lat\":12,\"lon\":181}}", null, null)]
    [InlineData("{\"coord\":{\"lat\":12}}", null, null)]
    [InlineData("{\"coord\":{\"lat\":\"NaN\",\"lon\":10}}", null, null)]
    [InlineData("{}", null, null)]
    public void ParkedLocationRequiresAValidCoordinatePair(string payload, double? latitude, double? longitude)
    {
        var state = new VehicleState { VehicleId = "vehicle-a", Vin = "SANITIZED-VIN", BridgeUpdatedAt = DateTimeOffset.UtcNow };
        using var document = JsonDocument.Parse(payload);
        var result = VehicleStateParser.WithLocation(state, document.RootElement);
        Assert.Equal(latitude, result.Latitude); Assert.Equal(longitude, result.Longitude);
        Assert.Equal(state.VehicleUpdatedAt, result.VehicleUpdatedAt);
        Assert.Equal(state.BridgeUpdatedAt, result.BridgeUpdatedAt);
        using var serialized = JsonDocument.Parse(HyundaiBridge.Mqtt.Contract.Serialize(result));
        if (latitude.HasValue) Assert.Equal(latitude, serialized.RootElement.GetProperty("latitude").GetDouble());
        else Assert.Equal(JsonValueKind.Null, serialized.RootElement.GetProperty("latitude").ValueKind);
        var existing = state with { Latitude = 10, Longitude = 20 };
        if (!latitude.HasValue) Assert.Equal(existing, VehicleStateParser.WithLocation(existing, document.RootElement));
    }

    [Theory]
    [InlineData(401, "upstream-secret")]
    [InlineData(403, "upstream-secret")]
    [InlineData(404, "upstream-secret")]
    [InlineData(429, "upstream-secret")]
    [InlineData(500, "upstream-secret")]
    [InlineData(200, "not-json-upstream-secret")]
    [InlineData(200, "{\"metaInfo\":{\"retCode\":\"F\"}}")]
    public async Task LocationFailureKeepsVehicleStateWithoutRetrying(int status, string payload)
    {
        using var fixture = new Fixture();
        using var tokens = JsonDocument.Parse(AuthenticationTests.Tokens);
        await fixture.Store.SaveAsync(HyundaiSession.Parse(tokens.RootElement, Fixture.AccountHash,
            "01234567-89ab-cdef-0123-456789abcdef", fixture.Clock.Now), CancellationToken.None);
        fixture.Http.Enqueue(_ => AuthenticationTests.Response(JsonSerializer.Serialize(new { accessToken = CcsToken, expiresTime = 86400 })));
        fixture.Http.Enqueue(_ => AuthenticationTests.Response("{\"metaInfo\":{\"retCode\":\"S\"},\"data\":" + Payload + "}"));
        fixture.Http.Enqueue(_ => AuthenticationTests.Response(payload, (HttpStatusCode)status));
        using var client = fixture.Client();
        var state = await client.GetStateAsync(Vehicle, CancellationToken.None);
        Assert.Equal(73, state.BatteryPercent); Assert.Equal(0, state.Latitude); Assert.Equal(0, state.Longitude);
        Assert.Equal(3, fixture.Http.RequestCount); Assert.Equal(0, fixture.Http.Remaining);
        Assert.DoesNotContain("upstream-secret", string.Join('\n', fixture.Log.Messages));
        if (status == 429)
        {
            var error = await Assert.ThrowsAsync<HyundaiException>(() => client.GetStateAsync(Vehicle, CancellationToken.None));
            Assert.Equal(429, error.StatusCode); Assert.Equal(3, fixture.Http.RequestCount);
        }
    }

    [Fact]
    public async Task LocationReadHonorsCallerCancellation()
    {
        using var fixture = new Fixture(); using var cancel = new CancellationTokenSource();
        using var tokens = JsonDocument.Parse(AuthenticationTests.Tokens);
        await fixture.Store.SaveAsync(HyundaiSession.Parse(tokens.RootElement, Fixture.AccountHash,
            "01234567-89ab-cdef-0123-456789abcdef", fixture.Clock.Now), CancellationToken.None);
        fixture.Http.Enqueue(_ => AuthenticationTests.Response(JsonSerializer.Serialize(new { accessToken = CcsToken, expiresTime = 86400 })));
        fixture.Http.Enqueue(_ => AuthenticationTests.Response("{\"metaInfo\":{\"retCode\":\"S\"},\"data\":" + Payload + "}"));
        fixture.Http.Enqueue((HttpRequestMessage _) =>
        {
            cancel.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(cancel.Token);
        });
        using var client = fixture.Client();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetStateAsync(Vehicle, cancel.Token));
        Assert.Equal(3, fixture.Http.RequestCount);
    }

    [Theory]
    [InlineData("000102030405060708090a0b0c0d0e0f", "d8d51c3015970d3570b211312783d83b")]
    [InlineData("5554535251504f4e4d4c4b4a49484746", "f49c54a7a4b0906609dac73880c4df2c")]
    public void HyundaiStampMatchesUpstreamProtocolVectors(string input, string expected)
        => Assert.Equal(expected, Convert.ToHexStringLower(new GspaStamp().EncryptBlock(Convert.FromHexString(input))));

    [Fact]
    public void StampFeedbackMatchesFixedUpstreamVector()
    {
        var stamp = new GspaStamp().Compute("0TSID123456789", 1748523600, "testuser");
        Assert.Equal("740f3b0febde3f415273415f5d9f6af84d1a8a256d16fa075bccad8507adce048100", Convert.ToHexStringLower(Convert.FromBase64String(stamp)));
        var id = Convert.FromBase64String(GspaStamp.RequestId("01234567-89ab-cdef-0123-456789abcdef", DateTimeOffset.Parse("2025-06-01T12:00:00Z")) + "=");
        Assert.Equal(14, id.Length);
        Assert.Equal("0123456789abcdef", Convert.ToHexStringLower(id.AsSpan(5, 8)));
        Assert.Equal(6, id[13]);
    }
}
