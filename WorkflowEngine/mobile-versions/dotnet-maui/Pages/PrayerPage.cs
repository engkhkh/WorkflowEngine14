using WorkflowErp.Services;

namespace WorkflowErp.Pages;

/// <summary>Today's prayer times for a chosen city (same algorithm as the portal), the next prayer and the Qibla bearing.</summary>
public class PrayerPage : ListPage
{
    private string _cc = Preferences.Default.Get("prayer.cc", "SA");
    private int _ci = Preferences.Default.Get("prayer.ci", 2);
    public PrayerPage() { Title = Loc.T("more.prayer"); }

    private static string Two(int n) => n.ToString("00");

    private View Chips(IEnumerable<(string label, bool on, Action pick)> items)
    {
        var f = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var (label, on, pick) in items)
        {
            var b = Ui.Btn(label, pick, ghost: !on); b.Margin = new Thickness(0, 0, 6, 6); b.Padding = new Thickness(12, 4); f.Children.Add(b);
        }
        return f;
    }

    protected override async Task Reload()
    {
        var spec = await PrayerSpec.Load();
        if (!spec.Cities.ContainsKey(_cc)) _cc = "SA";
        var list = spec.Cities[_cc]!.AsArray();
        _ci = Math.Clamp(_ci, 0, list.Count - 1);
        var city = list[_ci]!.AsArray();
        double lat = city[1]!.GetValue<double>(), lng = city[2]!.GetValue<double>(); var tz = city[3]!.ToString();
        var method = spec.DefaultMethod(_cc); var hanafi = spec.DefaultHanafi(_cc);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var (y, m, d) = Prayer.CivilDate(now, tz);
        var day = Prayer.ForDay(spec, y, m, d, lat, lng, tz, method, hanafi);
        var (np, at) = Prayer.Next(spec, now, lat, lng, tz, method, hanafi);
        string Fmt(long? ms) { if (ms == null) return "--:--"; var x = DateTimeOffset.FromUnixTimeMilliseconds(ms.Value + (long)Math.Round(day.Tz * 3600000)).UtcDateTime; return $"{Two(x.Hour)}:{Two(x.Minute)}"; }
        var mins = (int)Math.Max(0, Math.Round((at - now) / 60000.0));
        var (bearing, km) = Prayer.Qibla(lat, lng);

        Body.Children.Clear();
        Body.Children.Add(Ui.Card(new VerticalStackLayout { Spacing = 2, Children = {
            Ui.Text(Loc.T("pr.next"), 13, false, Ui.Dim), Ui.Text($"{Loc.T("pr." + np)}  {Fmt(at)}", 26, true, Ui.Primary), Ui.Text($"{Loc.T("pr.in")} {mins / 60}:{Two(mins % 60)}", 13, false, Ui.Dim) } }));
        var rows = new VerticalStackLayout { Spacing = 8 };
        foreach (var p in spec.Prayers)
        {
            var g = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            g.Add(Ui.Text(Loc.T("pr." + p), 15, p == np), 0); g.Add(Ui.Text(Fmt(day.At[p]), 15, true), 1);
            rows.Children.Add(g);
        }
        Body.Children.Add(Ui.Card(rows));
        Body.Children.Add(Ui.Card(new VerticalStackLayout { Spacing = 2, Children = {
            Ui.Text(Loc.T("pr.qibla"), 13, false, Ui.Dim), Ui.Text($"{Math.Round(bearing)}° {Loc.T("pr.fromNorth")}", 22, true), Ui.Text($"{Loc.T("pr.kaaba")}: {Math.Round(km)} km", 13, false, Ui.Dim) } }));

        var countries = spec.Cities.Select(kv => kv.Key).ToList();
        var pickers = new VerticalStackLayout { Spacing = 6 };
        pickers.Children.Add(Ui.Text(Loc.T("pr.country"), 13, false, Ui.Dim));
        pickers.Children.Add(Chips(countries.Select(c => (c, c == _cc, (Action)(() => { _cc = c; _ci = 0; Save(); _ = SafeReload(); })))));
        pickers.Children.Add(Ui.Text(Loc.T("pr.city"), 13, false, Ui.Dim));
        pickers.Children.Add(Chips(list.Select((c, i) => (c![0]!.ToString(), i == _ci, (Action)(() => { _ci = i; Save(); _ = SafeReload(); })))));
        Body.Children.Add(Ui.Card(pickers));
    }

    private void Save() { Preferences.Default.Set("prayer.cc", _cc); Preferences.Default.Set("prayer.ci", _ci); }
}
