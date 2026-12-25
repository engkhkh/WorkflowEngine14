import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import '../api.dart';
import '../app_state.dart';
import '../ui.dart';

/// Process reports built from the workflow instances and the user's open tasks: instances per process and status, and where tasks are waiting.
class ReportsScreen extends StatefulWidget {
  const ReportsScreen({super.key});
  @override
  State<ReportsScreen> createState() => _ReportsScreenState();
}

class _ReportsScreenState extends State<ReportsScreen> {
  List<WfInstance> instances = [];
  List<WfTask> tasks = [];
  bool busy = false;
  String err = '';

  @override
  void initState() {
    super.initState();
    load();
  }

  Future<void> load() async {
    setState(() { busy = true; err = ''; });
    try {
      final r = await Future.wait([Api.I.instances(), Api.I.tasks()]);
      instances = r[0] as List<WfInstance>;
      tasks = r[1] as List<WfTask>;
    } catch (e) {
      err = e.toString();
    }
    if (mounted) setState(() => busy = false);
  }

  Widget bar(String label, int value, int max) => Padding(
        padding: const EdgeInsets.symmetric(vertical: 5),
        child: Row(children: [
          Expanded(flex: 4, child: Text(label, overflow: TextOverflow.ellipsis)),
          Expanded(flex: 5, child: Padding(padding: const EdgeInsets.symmetric(horizontal: 8), child: LinearProgressIndicator(value: max == 0 ? 0 : value / max, minHeight: 7, borderRadius: BorderRadius.circular(6)))),
          Text('$value', style: const TextStyle(fontWeight: FontWeight.w700)),
        ]),
      );

  @override
  Widget build(BuildContext context) {
    final st = context.watch<AppState>();
    final byStatus = <String, int>{};
    final byProcess = <String, int>{};
    for (final i in instances) {
      byStatus[i.status] = (byStatus[i.status] ?? 0) + 1;
      byProcess[i.definitionName] = (byProcess[i.definitionName] ?? 0) + 1;
    }
    final byStep = <String, int>{};
    for (final t in tasks) { byStep[t.nodeName] = (byStep[t.nodeName] ?? 0) + 1; }
    List<MapEntry<String, int>> sorted(Map<String, int> m) => m.entries.toList()..sort((a, b) => b.value.compareTo(a.value));
    Widget section(String key, Map<String, int> m) {
      final rows = sorted(m);
      final max = rows.isEmpty ? 0 : rows.first.value;
      return Card(child: Padding(padding: const EdgeInsets.all(12), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(st.t(key), style: const TextStyle(fontWeight: FontWeight.w700)),
        const SizedBox(height: 6),
        if (rows.isEmpty) Text(st.t('rep.none'), style: const TextStyle(color: kDim)),
        for (final r in rows.take(10)) bar(r.key, r.value, max),
      ])));
    }

    return Scaffold(
      appBar: AppBar(title: Text(st.t('more.reports'))),
      body: RefreshIndicator(
        onRefresh: load,
        child: ListView(padding: const EdgeInsets.all(14), children: [
          if (busy) const LinearProgressIndicator(),
          if (err.isNotEmpty) Padding(padding: const EdgeInsets.all(8), child: Text(err, style: const TextStyle(color: kDanger))),
          Card(child: ListTile(title: Text(st.t('rep.total')), trailing: Text('${instances.length}', style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 18)))),
          section('rep.byStatus', byStatus),
          section('rep.byProcess', byProcess),
          section('rep.bottleneck', byStep),
        ]),
      ),
    );
  }
}
