using System.Text.Json.Nodes;
using WorkflowErp.Services;

namespace WorkflowErp.Pages;

/// <summary>Custom modules designed in the portal: the module list, a module's records and a form generated from its fields.</summary>
internal static class Cus
{
    public static string Title(JsonObject m) { var d = m["def"]; var a = d?["titleAr"]?.ToString(); return Loc.Ar && !string.IsNullOrEmpty(a) ? a! : d?["title"]?.ToString() ?? ""; }
    public static List<JsonObject> Fields(JsonObject m) => (m["def"]?["fields"] as JsonArray)?.Select(x => x!.AsObject()).ToList() ?? new();
    public static string Label(JsonObject f) { var a = f["labelAr"]?.ToString(); return Loc.Ar && !string.IsNullOrEmpty(a) ? a! : f["label"]?.ToString() ?? f["key"]?.ToString() ?? ""; }
}

public class CustomModulesPage : ListPage
{
    public CustomModulesPage() { Title = Loc.T("more.custom"); }
    protected override async Task Reload()
    {
        var mods = await Api.I.CusModules();
        Body.Children.Clear();
        if (mods.Count == 0) Body.Children.Add(Ui.Empty(Loc.T("cus.noModules")));
        foreach (var m in mods) { var mod = m; Body.Children.Add(Ui.Card(Ui.Text(Cus.Title(mod), 15, true), () => _ = Navigation.PushAsync(new CustomListPage(mod)))); }
    }
}

public class CustomListPage : ListPage
{
    private readonly JsonObject _mod;
    public CustomListPage(JsonObject mod) { _mod = mod; Title = Cus.Title(mod); }
    protected override async Task Reload()
    {
        var rows = await Api.I.CusRecords(_mod["key"]!.ToString());
        Body.Children.Clear();
        if (Api.I.Can("cus.manage")) Body.Children.Add(Ui.Btn("+ " + Loc.T("cus.new"), () => _ = Navigation.PushAsync(new CustomFormPage(_mod, null))));
        if (rows.Count == 0) Body.Children.Add(Ui.Empty(Loc.T("cus.none")));
        var cols = Cus.Fields(_mod).Take(2).ToList();
        foreach (var r in rows)
        {
            var rec = r;
            var col = new VerticalStackLayout { Spacing = 2, Children = { Ui.Text(rec["code"]?.ToString() ?? "", 15, true) } };
            foreach (var f in cols) col.Children.Add(Ui.Text($"{Cus.Label(f)}: {rec["data"]?[f["key"]!.ToString()]}", 13, false, Ui.Dim));
            Body.Children.Add(Ui.Card(col, () => _ = Navigation.PushAsync(new CustomFormPage(_mod, rec))));
        }
    }
}

public class CustomFormPage : ContentPage
{
    private readonly JsonObject _mod;
    private readonly JsonObject? _rec;
    private readonly Dictionary<string, View> _inputs = new();
    private readonly Label _err = new() { TextColor = Ui.Danger, Margin = new Thickness(14, 4) };
    private bool Editable => Api.I.Can("cus.manage");

    public CustomFormPage(JsonObject mod, JsonObject? rec)
    {
        _mod = mod; _rec = rec; BackgroundColor = Ui.Bg; FlowDirection = Loc.Flow;
        Title = rec == null ? Loc.T("cus.new") : rec["code"]?.ToString() ?? "";
        var data = rec?["data"] as JsonObject ?? new JsonObject();
        var stack = new VerticalStackLayout { Spacing = 2, Padding = new Thickness(0, 12) };
        foreach (var f in Cus.Fields(mod))
        {
            var key = f["key"]!.ToString(); var type = f["type"]?.ToString(); var label = Cus.Label(f) + (f["required"]?.GetValue<bool>() == true ? " *" : "");
            var cur = data[key]?.ToString() ?? "";
            View input;
            if (type == "checkbox") input = new Switch { IsToggled = bool.TryParse(cur, out var b) && b, IsEnabled = Editable, HorizontalOptions = LayoutOptions.Start };
            else if (type == "select")
            {
                var p = new Picker { IsEnabled = Editable, TextColor = Ui.Ink };
                foreach (var o in (f["options"] as JsonArray) ?? new JsonArray()) p.Items.Add(o?.ToString() ?? "");
                var i = p.Items.IndexOf(cur); if (i >= 0) p.SelectedIndex = i;
                input = p;
            }
            else
            {
                var e = Ui.Input(type == "date" ? "yyyy-MM-dd" : label, cur, enabled: Editable);
                e.Keyboard = type == "number" ? Keyboard.Numeric : type == "email" ? Keyboard.Email : type == "phone" ? Keyboard.Telephone : Keyboard.Text;
                input = e;
            }
            _inputs[key] = input;
            stack.Children.Add(Ui.Labeled(label, input));
        }
        stack.Children.Add(_err);
        if (Editable)
        {
            stack.Children.Add(Ui.Btn(Loc.T("erp.save"), () => _ = Save()));
            if (rec != null) stack.Children.Add(Ui.Btn(Loc.T("erp.delete"), () => _ = Remove(), danger: true));
        }
        Content = new ScrollView { Content = stack };
    }

    private async Task Save()
    {
        var body = _rec?["data"] is JsonObject d ? (JsonObject)JsonNode.Parse(d.ToJsonString())! : new JsonObject();
        foreach (var f in Cus.Fields(_mod))
        {
            var key = f["key"]!.ToString(); var type = f["type"]?.ToString(); var v = _inputs[key];
            string text = v switch { Switch s => s.IsToggled.ToString(), Picker p => p.SelectedItem?.ToString() ?? "", Entry e => e.Text ?? "", _ => "" };
            if (f["required"]?.GetValue<bool>() == true && type != "checkbox" && text.Trim() == "") { _err.Text = Loc.T("cus.required"); return; }
            if (type == "checkbox") body[key] = text == "True";
            else if (type == "number" && double.TryParse(text, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var n)) body[key] = n;
            else body[key] = text;
        }
        try
        {
            if (_rec == null) await Api.I.CusAdd(_mod["key"]!.ToString(), body); else await Api.I.CusSave(_mod["key"]!.ToString(), _rec["id"]!.ToString(), body);
            await Navigation.PopAsync();
        }
        catch (Exception x) { _err.Text = x.Message; }
    }

    private async Task Remove()
    {
        if (_rec == null || !await DisplayAlert(Loc.T("erp.confirmDelete"), "", Loc.T("erp.delete"), Loc.T("common.cancel"))) return;
        try { await Api.I.CusRemove(_mod["key"]!.ToString(), _rec["id"]!.ToString()); await Navigation.PopAsync(); }
        catch (Exception x) { _err.Text = x.Message; }
    }
}
