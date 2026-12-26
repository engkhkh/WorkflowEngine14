using WorkflowErp.Services;

namespace WorkflowErp.Pages;

/// <summary>Mushaf page viewer: page images are loaded online (same source as the desktop apps); the last page and a bookmark are remembered.</summary>
public class QuranPage : ListPage
{
    private int _page = Preferences.Default.Get("quran.page", 1);
    private int _mark = Preferences.Default.Get("quran.mark", 0);
    private string _panel = "";
    public QuranPage() { Title = Loc.T("more.quran"); }

    private static int Of(System.Text.Json.Nodes.JsonArray starts, int page)
    {
        var n = 1;
        for (var i = 0; i < starts.Count; i++) if (starts[i]!.GetValue<int>() <= page) n = i + 1;
        return n;
    }

    protected override async Task Reload()
    {
        var spec = await PrayerSpec.Load();
        var mf = spec.Raw["mushaf"]!.AsObject();
        var pages = mf["pages"]!.GetValue<int>();
        var surahs = mf["surahAr"]!.AsArray(); var juz = mf["juzAr"]!.AsArray();
        var sStart = mf["surahStart"]!.AsArray(); var jStart = mf["juzStart"]!.AsArray();
        _page = Math.Clamp(_page, 1, pages);
        void Go(int p) { _page = Math.Clamp(p, 1, pages); _panel = ""; Preferences.Default.Set("quran.page", _page); _ = SafeReload(); }

        Body.Children.Clear();
        var head = new VerticalStackLayout { Spacing = 6 };
        head.Children.Add(Ui.Text($"{Loc.T("qr.surah")} {surahs[Of(sStart, _page) - 1]} · {Loc.T("qr.juz")} {Of(jStart, _page)} · {Loc.T("qr.page")} {_page}/{pages}", 14, true));
        var bar = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        void Add(string text, Action a) { var b = Ui.Btn(text, a, ghost: true); b.Margin = new Thickness(0, 0, 6, 6); bar.Children.Add(b); }
        Add(Loc.T("qr.surah"), () => { _panel = _panel == "surah" ? "" : "surah"; _ = SafeReload(); });
        Add(Loc.T("qr.juz"), () => { _panel = _panel == "juz" ? "" : "juz"; _ = SafeReload(); });
        Add(Loc.T("qr.bookmark"), () => { _mark = _page; Preferences.Default.Set("quran.mark", _mark); _ = SafeReload(); });
        if (_mark > 0) Add($"{Loc.T("qr.goBookmark")} ({_mark})", () => Go(_mark));
        head.Children.Add(bar);
        Body.Children.Add(Ui.Card(head));

        if (_panel != "")
        {
            var names = _panel == "surah" ? surahs : juz; var starts = _panel == "surah" ? sStart : jStart;
            var list = new VerticalStackLayout { Spacing = 10 };
            for (var i = 0; i < names.Count; i++) { var start = starts[i]!.GetValue<int>(); list.Children.Add(Ui.Card(Ui.Text($"{i + 1}. {names[i]}", 14), () => Go(start))); }
            Body.Children.Add(list);
        }

        var url = $"{mf["base"]!.ToString().TrimEnd('/')}/{_page:000}.png";
        Body.Children.Add(new Image { Source = ImageSource.FromUri(new Uri(url)), Aspect = Aspect.AspectFit, BackgroundColor = Colors.White, Margin = new Thickness(10, 8) });
        Body.Children.Add(Ui.Text(Loc.T("qr.offline"), 12, false, Ui.Dim));
        var nav = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }, Margin = new Thickness(10, 6), ColumnSpacing = 8 };
        var next = Ui.Btn(Loc.T("qr.next"), () => Go(_page + 1)); next.IsEnabled = _page < pages;
        var prev = Ui.Btn(Loc.T("qr.prev"), () => Go(_page - 1), ghost: true); prev.IsEnabled = _page > 1;
        nav.Add(next, 0); nav.Add(prev, 1);
        Body.Children.Add(nav);
    }
}
