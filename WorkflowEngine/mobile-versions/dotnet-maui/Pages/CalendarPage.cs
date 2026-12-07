using System.Globalization;
using System.Text.Json.Nodes;
using WorkflowErp.Services;

namespace WorkflowErp.Pages;

/// <summary>Agenda of the next 30 days and the to-do list; privileges cal.* are checked by the server.</summary>
public class CalendarPage : ListPage
{
    private bool _agenda = true;
    public CalendarPage() { Title = Loc.T("more.calendar"); }

    internal static string Fmt(JsonNode? iso)
    {
        var s = iso?.ToString();
        return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "";
    }

    protected override async Task Reload()
    {
        var from = DateTime.Today;
        var events = (await Api.I.CalEvents(from, from.AddDays(30))).Where(x => x["kind"]?.ToString() != "todo").OrderBy(x => x["start"]?.ToString()).ToList();
        var todos = await Api.I.CalTodos();
        Body.Children.Clear();
        var tabs = new HorizontalStackLayout { Children = { Ui.Btn(Loc.T("cal.agenda"), () => { _agenda = true; _ = SafeReload(); }, ghost: !_agenda), Ui.Btn(Loc.T("cal.todos"), () => { _agenda = false; _ = SafeReload(); }, ghost: _agenda) } };
        Body.Children.Add(tabs);
        var kind = _agenda ? "event" : "todo";
        Body.Children.Add(Ui.Btn("+ " + Loc.T(_agenda ? "cal.newEvent" : "cal.newTodo"), () => _ = Navigation.PushAsync(new CalendarFormPage(kind))));
        var rows = _agenda ? events : todos;
        if (rows.Count == 0) Body.Children.Add(Ui.Empty(Loc.T(_agenda ? "cal.none" : "cal.noTodos")));
        foreach (var r in rows)
        {
            var id = r["id"]?.ToString() ?? ""; var kindOf = r["kind"]?.ToString(); var done = r["status"]?.ToString() == "Done";
            var col = new VerticalStackLayout { Spacing = 4 };
            var title = Ui.Text(r["title"]?.ToString() ?? "", 15, true);
            if (done) title.TextDecorations = TextDecorations.Strikethrough;
            col.Children.Add(title);
            var when = Fmt(r["start"]) + (r["end"] != null && Fmt(r["end"]) != "" ? " → " + Fmt(r["end"]) : "");
            if (when.Trim() != "") col.Children.Add(Ui.Text(when, 13, false, Ui.Dim));
            var loc = r["data"]?["location"]?.ToString();
            if (!string.IsNullOrEmpty(loc)) col.Children.Add(Ui.Text(loc!, 13, false, Ui.Dim));
            if (kindOf == "meeting") col.Children.Add(Ui.Chip(Loc.T("cal.meeting")));
            if (kindOf == "todo") col.Children.Add(Ui.Text(Loc.T("cal.toggleDone"), 11, false, Ui.Dim));
            col.Children.Add(Ui.Btn(Loc.T("erp.delete"), async () =>
            {
                if (!await DisplayAlert(Loc.T("erp.confirmDelete"), "", Loc.T("erp.delete"), Loc.T("common.cancel"))) return;
                try { await Api.I.CalRemove(id); await SafeReload(); } catch (Exception e) { await DisplayAlert(Loc.T("common.error"), e.Message, Loc.T("common.ok")); }
            }, ghost: true));
            Body.Children.Add(Ui.Card(col, kindOf == "todo" ? (Action)(async () =>
            {
                try { await Api.I.CalToggle(id); await SafeReload(); } catch (Exception e) { await DisplayAlert(Loc.T("common.error"), e.Message, Loc.T("common.ok")); }
            }) : null));
        }
    }
}

public class CalendarFormPage : ContentPage
{
    private readonly string _kind;
    private readonly Entry _title, _start, _end, _location, _notes;
    private readonly Label _err = new() { TextColor = Ui.Danger, Margin = new Thickness(14, 4) };

    public CalendarFormPage(string kind)
    {
        _kind = kind; BackgroundColor = Ui.Bg; FlowDirection = Loc.Flow;
        Title = Loc.T(kind == "event" ? "cal.newEvent" : "cal.newTodo");
        var s = DateTime.Now.Date.AddHours(DateTime.Now.Hour + 1);
        _title = Ui.Input(Loc.T("cal.title"));
        _start = Ui.Input(Loc.T("cal.start"), s.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        _end = Ui.Input(Loc.T("cal.end"), s.AddHours(1).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        _location = Ui.Input(Loc.T("cal.location"));
        _notes = Ui.Input(Loc.T("cal.notes"));
        var stack = new VerticalStackLayout { Spacing = 2, Padding = new Thickness(0, 12) };
        stack.Children.Add(Ui.Labeled(Loc.T("cal.title"), _title));
        stack.Children.Add(Ui.Labeled(Loc.T("cal.start"), _start));
        if (kind == "event") { stack.Children.Add(Ui.Labeled(Loc.T("cal.end"), _end)); stack.Children.Add(Ui.Labeled(Loc.T("cal.location"), _location)); }
        stack.Children.Add(Ui.Labeled(Loc.T("cal.notes"), _notes));
        stack.Children.Add(_err);
        stack.Children.Add(Ui.Btn(Loc.T("erp.save"), () => _ = Save()));
        Content = new ScrollView { Content = stack };
    }

    private static string? ToIso(string? s) => DateTime.TryParseExact((s ?? "").Trim(), new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
        ? DateTime.SpecifyKind(d, DateTimeKind.Local).ToUniversalTime().ToString("o") : null;

    private async Task Save()
    {
        var ev = _kind == "event";
        if (string.IsNullOrWhiteSpace(_title.Text)) { _err.Text = Loc.T("cus.required"); return; }
        var s = ev || !string.IsNullOrWhiteSpace(_start.Text) ? ToIso(_start.Text) : null; var e = ev ? ToIso(_end.Text) : null;
        if (((ev || !string.IsNullOrWhiteSpace(_start.Text)) && s == null) || (ev && e == null)) { _err.Text = Loc.T("cal.badTime"); return; }
        try
        {
            await Api.I.CalCreate(new JsonObject { ["kind"] = _kind, ["title"] = _title.Text!.Trim(), ["start"] = s, ["end"] = e, ["notes"] = _notes.Text ?? "", ["location"] = _location.Text ?? "" });
            await Navigation.PopAsync();
        }
        catch (Exception x) { _err.Text = x.Message; }
    }
}
