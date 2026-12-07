import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import '../api.dart';
import '../app_state.dart';
import '../ui.dart';

String _two(int n) => n.toString().padLeft(2, '0');
String _fmt(dynamic iso) {
  if (iso == null) return '';
  final d = DateTime.tryParse(iso.toString())?.toLocal();
  return d == null ? '' : '${d.year}-${_two(d.month)}-${_two(d.day)} ${_two(d.hour)}:${_two(d.minute)}';
}

/// "yyyy-MM-dd HH:mm" in the phone's zone -> ISO (the server stores UTC); null when it doesn't parse
String? _toIso(String s) {
  final m = RegExp(r'^(\d{4})-(\d{2})-(\d{2})[ T](\d{2}):(\d{2})$').firstMatch(s.trim());
  if (m == null) return null;
  return DateTime(int.parse(m[1]!), int.parse(m[2]!), int.parse(m[3]!), int.parse(m[4]!), int.parse(m[5]!)).toUtc().toIso8601String();
}

/// Agenda of the next 30 days and the to-do list; privileges cal.* are checked by the server.
class CalendarScreen extends StatefulWidget {
  const CalendarScreen({super.key});
  @override
  State<CalendarScreen> createState() => _CalendarScreenState();
}

class _CalendarScreenState extends State<CalendarScreen> {
  List<Map<String, dynamic>> events = [], todos = [];
  bool busy = false, agenda = true;
  String err = '';

  @override
  void initState() {
    super.initState();
    load();
  }

  Future<void> load() async {
    setState(() { busy = true; err = ''; });
    try {
      final now = DateTime.now();
      final from = DateTime(now.year, now.month, now.day);
      final e = await Api.I.calEvents(from, from.add(const Duration(days: 30)));
      final td = await Api.I.calTodos();
      e.removeWhere((x) => x['kind'] == 'todo');
      e.sort((a, b) => '${a['start']}'.compareTo('${b['start']}'));
      if (mounted) setState(() { events = e; todos = td; });
    } catch (x) {
      if (mounted) setState(() => err = x.toString());
    }
    if (mounted) setState(() => busy = false);
  }

  Future<void> toggle(String id) async {
    try { await Api.I.calToggle(id); await load(); } catch (x) { if (mounted) snack(context, x.toString()); }
  }

  Future<void> remove(String id) async {
    final st = context.read<AppState>();
    final ok = await showDialog<bool>(context: context, builder: (c) => AlertDialog(title: Text(st.t('erp.confirmDelete')), actions: [
      TextButton(onPressed: () => Navigator.pop(c, false), child: Text(st.t('common.cancel'))),
      TextButton(onPressed: () => Navigator.pop(c, true), child: Text(st.t('erp.delete'))),
    ]));
    if (ok != true) return;
    try { await Api.I.calRemove(id); await load(); } catch (x) { if (mounted) snack(context, x.toString()); }
  }

  @override
  Widget build(BuildContext context) {
    final st = context.watch<AppState>();
    final rows = agenda ? events : todos;
    return Scaffold(
      appBar: AppBar(title: Text(st.t('more.calendar'))),
      floatingActionButton: FloatingActionButton(
        child: const Icon(Icons.add),
        onPressed: () async {
          final saved = await Navigator.push<bool>(context, MaterialPageRoute(builder: (_) => CalendarFormScreen(kind: agenda ? 'event' : 'todo')));
          if (saved == true) load();
        },
      ),
      body: Column(children: [
        Pad(child: SegmentedButton<bool>(
          segments: [ButtonSegment(value: true, label: Text(st.t('cal.agenda'))), ButtonSegment(value: false, label: Text(st.t('cal.todos')))],
          selected: {agenda},
          onSelectionChanged: (s) => setState(() => agenda = s.first),
        )),
        if (err.isNotEmpty) Pad(child: Text(err, style: const TextStyle(color: kDanger))),
        Expanded(child: RefreshIndicator(onRefresh: load, child: rows.isEmpty
            ? ListView(children: [if (!busy) EmptyText(st.t(agenda ? 'cal.none' : 'cal.noTodos'))])
            : ListView(children: [
                for (final r in rows)
                  Pad(child: Card(child: ListTile(
                    title: Text('${r['title'] ?? ''}', style: TextStyle(fontWeight: FontWeight.w600, decoration: r['status'] == 'Done' ? TextDecoration.lineThrough : null)),
                    subtitle: Text([
                      if (r['start'] != null) _fmt(r['start']) + (r['end'] != null ? ' → ${_fmt(r['end'])}' : ''),
                      if ((r['data'] is Map) && '${(r['data'] as Map)['location'] ?? ''}'.isNotEmpty) '${(r['data'] as Map)['location']}',
                      if (r['kind'] == 'todo') st.t('cal.toggleDone'),
                    ].join('\n')),
                    isThreeLine: true,
                    leading: r['kind'] == 'meeting' ? Chip2(st.t('cal.meeting')) : (r['status'] == 'Done' ? const Icon(Icons.check_circle, color: kOk) : null),
                    trailing: IconButton(icon: const Icon(Icons.delete_outline), onPressed: () => remove('${r['id']}')),
                    onTap: r['kind'] == 'todo' ? () => toggle('${r['id']}') : null,
                  ))),
              ]))),
      ]),
    );
  }
}

class CalendarFormScreen extends StatefulWidget {
  const CalendarFormScreen({super.key, required this.kind});
  final String kind;
  @override
  State<CalendarFormScreen> createState() => _CalendarFormScreenState();
}

class _CalendarFormScreenState extends State<CalendarFormScreen> {
  final title = TextEditingController(), start = TextEditingController(), end = TextEditingController(), location = TextEditingController(), notes = TextEditingController();
  String err = '';
  bool busy = false;

  @override
  void initState() {
    super.initState();
    final n = DateTime.now();
    final s = DateTime(n.year, n.month, n.day, n.hour).add(const Duration(hours: 1));
    start.text = _fmt(s.toUtc().toIso8601String());
    end.text = _fmt(s.add(const Duration(hours: 1)).toUtc().toIso8601String());
  }

  Future<void> save() async {
    final st = context.read<AppState>();
    final ev = widget.kind == 'event';
    if (title.text.trim().isEmpty) { setState(() => err = st.t('cus.required')); return; }
    final s = (ev || start.text.trim().isNotEmpty) ? _toIso(start.text) : null;
    final e = ev ? _toIso(end.text) : null;
    if (((ev || start.text.trim().isNotEmpty) && s == null) || (ev && e == null)) { setState(() => err = st.t('cal.badTime')); return; }
    setState(() { busy = true; err = ''; });
    try {
      await Api.I.calCreate({'kind': widget.kind, 'title': title.text.trim(), 'start': s, 'end': e, 'notes': notes.text, 'location': location.text});
      if (mounted) Navigator.pop(context, true);
    } catch (x) {
      if (mounted) setState(() { err = x.toString(); busy = false; });
    }
  }

  @override
  Widget build(BuildContext context) {
    final st = context.watch<AppState>();
    final ev = widget.kind == 'event';
    return Scaffold(
      appBar: AppBar(title: Text(st.t(ev ? 'cal.newEvent' : 'cal.newTodo'))),
      body: ListView(padding: const EdgeInsets.all(16), children: [
        TextField(controller: title, decoration: InputDecoration(labelText: st.t('cal.title'))),
        TextField(controller: start, decoration: InputDecoration(labelText: st.t('cal.start'))),
        if (ev) TextField(controller: end, decoration: InputDecoration(labelText: st.t('cal.end'))),
        if (ev) TextField(controller: location, decoration: InputDecoration(labelText: st.t('cal.location'))),
        TextField(controller: notes, maxLines: 3, decoration: InputDecoration(labelText: st.t('cal.notes'))),
        if (err.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 8), child: Text(err, style: const TextStyle(color: kDanger))),
        const SizedBox(height: 12),
        FilledButton(onPressed: busy ? null : save, child: Text(st.t('erp.save'))),
      ]),
    );
  }
}
