using WorkflowErp.Services;

namespace WorkflowErp.Pages;

public class MorePage : ListPage
{
    private readonly Action _onLangChanged;
    public MorePage(Action onLangChanged) { _onLangChanged = onLangChanged; Title = Loc.T("tab.more"); }

    protected override Task Reload()
    {
        var s = Api.I.Session;
        Body.Children.Clear();
        Body.Children.Add(Ui.Card(new VerticalStackLayout
        {
            Spacing = 2,
            Children = { Ui.Text(Loc.T("more.signedInAs"), 12, false, Ui.Dim), Ui.Text(s?.DisplayName ?? "", 17, true), Ui.Text($"{s?.Username} · {s?.Role}", 13, false, Ui.Dim) }
        }));
        if (!string.IsNullOrEmpty(s?.TenantName)) Body.Children.Add(Ui.Card(Ui.Text($"{Loc.T("more.workspace")}: {s!.TenantName}")));
        Body.Children.Add(Ui.Btn(Loc.T("more.quran"), () => _ = Navigation.PushAsync(new QuranPage()), ghost: true));
        Body.Children.Add(Ui.Btn(Loc.T("more.prayer"), () => _ = Navigation.PushAsync(new PrayerPage()), ghost: true));
        Body.Children.Add(Ui.Btn(Loc.T("more.reports"), () => _ = Navigation.PushAsync(new ReportsPage()), ghost: true));
        if (Api.I.Can("cal.view")) Body.Children.Add(Ui.Btn(Loc.T("more.calendar"), () => _ = Navigation.PushAsync(new CalendarPage()), ghost: true));
        if (Api.I.Can("cus.view")) Body.Children.Add(Ui.Btn(Loc.T("more.custom"), () => _ = Navigation.PushAsync(new CustomModulesPage()), ghost: true));
        var row = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var l in Loc.Languages) { var code = l.Code; row.Children.Add(Ui.Btn(l.Name, () => Switch(code), ghost: Loc.Lang != code)); }
        Body.Children.Add(Ui.Card(new VerticalStackLayout { Children = { Ui.Text(Loc.T("more.language"), 12, false, Ui.Dim), row } }));
        Body.Children.Add(Ui.Card(new VerticalStackLayout { Children = { Ui.Text(Loc.T("more.server"), 12, false, Ui.Dim), Ui.Text(s?.Server ?? "") } }));
        Body.Children.Add(Ui.Btn(Loc.T("more.signout"), () => Api.I.SignOut(), danger: true));
        return Task.CompletedTask;
    }

    private void Switch(string l) { if (Loc.Lang == l) return; Loc.SetLang(l); _onLangChanged(); }
}
