using System.Text.Json.Nodes;

namespace WorkflowErp.Services;

/// <summary>Prayer times (the "PrayTimes" astronomical algorithm): a port of the portal's prayer-times.ts, so every client shows the same minutes.</summary>
public sealed class PrayerSpec
{
    public JsonObject Raw { get; }
    private PrayerSpec(JsonObject raw) { Raw = raw; }
    private static PrayerSpec? _i;
    public static async Task<PrayerSpec> Load()
    {
        if (_i != null) return _i;
        await using var s = await FileSystem.OpenAppPackageFileAsync("muslim.json");
        using var r = new StreamReader(s);
        _i = new PrayerSpec(JsonNode.Parse(await r.ReadToEndAsync())!.AsObject());
        return _i;
    }

    public List<string> Prayers => Raw["prayers"]!.AsArray().Select(x => x!.ToString()).ToList();
    public JsonObject Cities => Raw["cities"]!.AsObject();
    public JsonObject Method(string? id)
    {
        var ms = Raw["methods"]!.AsArray().Select(x => x!.AsObject()).ToList();
        return ms.FirstOrDefault(m => m["id"]?.ToString() == id) ?? ms[0];
    }
    public string DefaultMethod(string cc) => Raw["defaultMethod"]![cc.ToUpperInvariant()]?.ToString() ?? "mwl";
    public bool DefaultHanafi(string cc) => Raw["hanafi"]!.AsArray().Any(x => x!.ToString() == cc.ToUpperInvariant());
}

public static class Prayer
{
    private const double R = Math.PI / 180;
    private static double Sin(double d) => Math.Sin(d * R);
    private static double Cos(double d) => Math.Cos(d * R);
    private static double Tan(double d) => Math.Tan(d * R);
    private static double ArcSin(double x) => x >= -1 && x <= 1 ? Math.Asin(x) / R : double.NaN;
    private static double ArcCos(double x) => x >= -1 && x <= 1 ? Math.Acos(x) / R : double.NaN;
    private static double ArcTan2(double y, double x) => Math.Atan2(y, x) / R;
    private static double ArcCot(double x) => Math.Atan(1 / x) / R;
    private static double FixAngle(double a) => a - 360 * Math.Floor(a / 360);
    private static double FixHour(double a) => double.IsNaN(a) ? double.NaN : a - 24 * Math.Floor(a / 24);

    private static double Julian(int y, int m, int d)
    {
        if (m <= 2) { y -= 1; m += 12; }
        var a = Math.Floor(y / 100.0); var b = 2 - a + Math.Floor(a / 4);
        return Math.Floor(365.25 * (y + 4716)) + Math.Floor(30.6001 * (m + 1)) + d + b - 1524.5;
    }

    private static (double decl, double eqt) Sun(double jd)
    {
        var dd = jd - 2451545.0; var g = FixAngle(357.529 + 0.98560028 * dd); var q = FixAngle(280.459 + 0.98564736 * dd);
        var l = FixAngle(q + 1.915 * Sin(g) + 0.020 * Sin(2 * g)); var e = 23.439 - 0.00000036 * dd;
        var ra = ArcTan2(Cos(e) * Sin(l), Cos(l)) / 15;
        return (ArcSin(Sin(e) * Sin(l)), q / 15 - FixHour(ra));
    }

    /// <summary>Local hour of day (fractional) per prayer on a civil date; tz = UTC offset in hours.</summary>
    public static Dictionary<string, double> Hours(PrayerSpec spec, int year, int month, int day, double lat, double lng, double tz, string? method, bool hanafi, string highLat = "angle")
    {
        var m = spec.Method(method);
        var jd = Julian(year, month, day) - lng / (15 * 24);
        double MidDay(double t) => FixHour(12 - Sun(jd + t).eqt);
        double AngleTime(double angle, double t, bool ccw, double la)
        {
            var decl = Sun(jd + t).decl;
            var v = (-Sin(angle) - Sin(decl) * Sin(la)) / (Cos(decl) * Cos(la));
            return MidDay(t) + ArcCos(v) / 15 * (ccw ? -1 : 1);
        }
        double AsrTime(double factor, double t) { var decl = Sun(jd + t).decl; return AngleTime(-ArcCot(factor + Tan(Math.Abs(lat - decl))), t, false, lat); }
        const double riseSet = 0.833;
        var mg = m["maghrib"]; var ish = m["isha"]; var fajrAngle = m["fajr"]!.GetValue<double>();
        static bool IsNum(JsonNode? n) => n is JsonValue;
        Dictionary<string, double> Raw(double la) => new()
        {
            ["fajr"] = AngleTime(fajrAngle, 5.0 / 24, true, la), ["sunrise"] = AngleTime(riseSet, 6.0 / 24, true, la), ["dhuhr"] = MidDay(12.0 / 24),
            ["asr"] = AsrTime(hanafi ? 2 : 1, 13.0 / 24), ["sunset"] = AngleTime(riseSet, 18.0 / 24, false, la),
            ["maghrib"] = IsNum(mg) ? AngleTime(mg!.GetValue<double>(), 18.0 / 24, false, la) : double.NaN,
            ["isha"] = IsNum(ish) ? AngleTime(ish!.GetValue<double>(), 18.0 / 24, false, la) : double.NaN,
        };
        var t = Raw(lat);
        if (double.IsNaN(t["sunrise"]) || double.IsNaN(t["sunset"]))
        {
            var c = Raw((lat >= 0 ? 1 : -1) * 48.6);
            c["dhuhr"] = t["dhuhr"]; c["asr"] = double.IsNaN(t["asr"]) ? c["asr"] : t["asr"]; t = c;
        }
        var maghrib = mg is JsonObject mo ? t["sunset"] + mo["min"]!.GetValue<double>() / 60 : IsNum(mg) ? t["maghrib"] : t["sunset"];
        var fajr = t["fajr"];
        var isha = ish is JsonObject io ? maghrib + io["min"]!.GetValue<double>() / 60 : t["isha"];
        if (Math.Abs(lat) > 48)
        {
            var night = FixHour(t["sunrise"] - t["sunset"]);
            double Portion(double a) => highLat == "middle" ? night / 2 : highLat == "seventh" ? night / 7 : a / 60 * night;
            var fl = Portion(fajrAngle);
            if (double.IsNaN(fajr) || FixHour(t["sunrise"] - fajr) > fl) fajr = t["sunrise"] - fl;
            if (IsNum(ish)) { var il = Portion(ish!.GetValue<double>()); if (double.IsNaN(isha) || FixHour(isha - t["sunset"]) > il) isha = t["sunset"] + il; }
        }
        var shift = tz - lng / 15;
        var outp = new Dictionary<string, double> { ["fajr"] = fajr, ["sunrise"] = t["sunrise"], ["dhuhr"] = t["dhuhr"], ["asr"] = t["asr"], ["maghrib"] = maghrib, ["isha"] = isha };
        return spec.Prayers.ToDictionary(p => p, p => outp[p] + shift);
    }

    public static double TzOffsetHours(string name, long atMs)
    {
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(name);
            return Math.Round(tz.GetUtcOffset(DateTimeOffset.FromUnixTimeMilliseconds(atMs)).TotalMinutes) / 60;
        }
        catch { return 0; }
    }

    public static (int y, int m, int d) CivilDate(long atMs, string tzName)
    {
        var d = DateTimeOffset.FromUnixTimeMilliseconds(atMs + (long)Math.Round(TzOffsetHours(tzName, atMs) * 3600000)).UtcDateTime;
        return (d.Year, d.Month, d.Day);
    }

    public sealed record Day(double Tz, Dictionary<string, long?> At);

    public static Day ForDay(PrayerSpec spec, int y, int m, int d, double lat, double lng, string tzName, string? method, bool hanafi)
    {
        var noon = new DateTimeOffset(y, m, d, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var tz = TzOffsetHours(tzName, noon - (long)Math.Round(TzOffsetHours(tzName, noon) * 3600000));
        var hours = Hours(spec, y, m, d, lat, lng, tz, method, hanafi);
        var b = new DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        return new Day(tz, spec.Prayers.ToDictionary(p => p, p => double.IsNaN(hours[p]) ? (long?)null : b + (long)Math.Round((hours[p] - tz) * 3600) * 1000));
    }

    public static (string prayer, long at) Next(PrayerSpec spec, long nowMs, double lat, double lng, string tzName, string? method, bool hanafi)
    {
        var (y, m, d) = CivilDate(nowMs, tzName);
        for (var k = 0; k < 3; k++)
        {
            var dt = new DateTime(y, m, d, 0, 0, 0, DateTimeKind.Utc).AddDays(k);
            var t = ForDay(spec, dt.Year, dt.Month, dt.Day, lat, lng, tzName, method, hanafi);
            foreach (var p in spec.Prayers) { var a = t.At[p]; if (a != null && a > nowMs) return (p, a.Value); }
        }
        return ("fajr", nowMs);
    }

    /// <summary>Qibla bearing (degrees from north) and distance to the Kaaba (km).</summary>
    public static (double bearing, double km) Qibla(double lat, double lng)
    {
        const double kl = 21.422487, kg = 39.826206;
        var dl = (kg - lng) * R; var y = Math.Sin(dl);
        var x = Math.Cos(lat * R) * Math.Tan(kl * R) - Math.Sin(lat * R) * Math.Cos(dl);
        var a = Math.Pow(Math.Sin((kl - lat) * R / 2), 2) + Math.Cos(lat * R) * Math.Cos(kl * R) * Math.Pow(Math.Sin(dl / 2), 2);
        return ((Math.Atan2(y, x) / R + 360) % 360, 12742 * Math.Asin(Math.Sqrt(a)));
    }
}
