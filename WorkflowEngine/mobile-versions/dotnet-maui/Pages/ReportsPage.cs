using WorkflowErp.Services;

namespace WorkflowErp.Pages;

/// <summary>Process reports built from the workflow instances and the user's open tasks.</summary>
public class ReportsPage : ListPage
{
    public ReportsPage() { Title = Loc.T("more.reports"); }

    private static List<KeyValuePair<string, int>> Count(IEnumerable<string> xs) =>
        xs.GroupBy(x => x).Select(g => new KeyValuePair<string, int>(g.Key, g.Count())).OrderByDescending(x => x.Value).Take(10).ToList();

    private View Section(string key, List<KeyValuePair<string, int>> rows)
    {
        var col = new VerticalStackLayout { Spacing = 6, Children = { Ui.Text(Loc.T(key), 15, true) } };
        if (rows.Count == 0) col.Children.Add(Ui.Text(Loc.T("rep.none"), 13, false, Ui.Dim));
        var max = rows.Count == 0 ? 0 : rows[0].Value;
        foreach (var r in rows)
        {
            var bar = new ProgressBar { Progress = max == 0 ? 0 : (double)r.Value / max, ProgressColor = Ui.Primary, HorizontalOptions = LayoutOptions.Fill };
            var line = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
            line.Add(Ui.Text(r.Key, 13, false), 0); line.Add(bar, 1); line.Add(Ui.Text(r.Value.ToString(), 13, true), 2);
            col.Children.Add(line);
        }
        return Ui.Card(col);
    }

    protected override async Task Reload()
    {
        var inst = await Api.I.Instances();
        var tasks = await Api.I.Tasks();
        Body.Children.Clear();
        Body.Children.Add(Ui.Card(Ui.Text($"{Loc.T("rep.total")}: {inst.Count}", 15, true)));
        Body.Children.Add(Section("rep.byStatus", Count(inst.Select(i => i.Status))));
        Body.Children.Add(Section("rep.byProcess", Count(inst.Select(i => i.DefinitionName))));
        Body.Children.Add(Section("rep.bottleneck", Count(tasks.Select(t => t.NodeName))));
    }
}
