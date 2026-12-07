import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import '../api.dart';
import '../app_state.dart';
import '../ui.dart';

String _title(Map<String, dynamic> m, bool ar) {
  final d = Map<String, dynamic>.from(m['def'] as Map);
  final a = d['titleAr']?.toString() ?? '';
  return ar && a.isNotEmpty ? a : '${d['title'] ?? ''}';
}

List<Map<String, dynamic>> _fields(Map<String, dynamic> m) =>
    ((Map<String, dynamic>.from(m['def'] as Map))['fields'] as List? ?? []).map((e) => Map<String, dynamic>.from(e as Map)).toList();

String _label(Map<String, dynamic> f, bool ar) {
  final a = f['labelAr']?.toString() ?? '';
  return ar && a.isNotEmpty ? a : '${f['label'] ?? f['key']}';
}

/// Custom modules designed in the portal: the module list, a module's records and a form generated from its fields.
class CustomModulesScreen extends StatefulWidget {
  const CustomModulesScreen({super.key});
  @override
  State<CustomModulesScreen> createState() => _CustomModulesScreenState();
}

class _CustomModulesScreenState extends State<CustomModulesScreen> {
  List<Map<String, dynamic>> mods = [];
  bool busy = true;
  String err = '';

  @override
  void initState() {
    super.initState();
    load();
  }

  Future<void> load() async {
    setState(() { busy = true; err = ''; });
    try { final m = await Api.I.cusModules(); if (mounted) setState(() => mods = m); } catch (x) { if (mounted) setState(() => err = x.toString()); }
    if (mounted) setState(() => busy = false);
  }

  @override
  Widget build(BuildContext context) {
    final st = context.watch<AppState>();
    return Scaffold(
      appBar: AppBar(title: Text(st.t('more.custom'))),
      body: RefreshIndicator(onRefresh: load, child: ListView(children: [
        if (err.isNotEmpty) Pad(child: Text(err, style: const TextStyle(color: kDanger))),
        if (!busy && mods.isEmpty) EmptyText(st.t('cus.noModules')),
        for (final m in mods)
          Pad(child: Card(child: ListTile(title: Text(_title(m, st.ar), style: const TextStyle(fontWeight: FontWeight.w600)), trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => CustomListScreen(mod: m)))))),
      ])),
    );
  }
}

class CustomListScreen extends StatefulWidget {
  const CustomListScreen({super.key, required this.mod});
  final Map<String, dynamic> mod;
  @override
  State<CustomListScreen> createState() => _CustomListScreenState();
}

class _CustomListScreenState extends State<CustomListScreen> {
  List<Map<String, dynamic>> rows = [];
  bool busy = true;
  String err = '';

  @override
  void initState() {
    super.initState();
    load();
  }

  Future<void> load() async {
    setState(() { busy = true; err = ''; });
    try { final r = await Api.I.cusRecords('${widget.mod['key']}'); if (mounted) setState(() => rows = r); } catch (x) { if (mounted) setState(() => err = x.toString()); }
    if (mounted) setState(() => busy = false);
  }

  Future<void> open(Map<String, dynamic>? rec) async {
    final saved = await Navigator.push<bool>(context, MaterialPageRoute(builder: (_) => CustomFormScreen(mod: widget.mod, rec: rec)));
    if (saved == true) load();
  }

  @override
  Widget build(BuildContext context) {
    final st = context.watch<AppState>();
    final cols = _fields(widget.mod).take(2).toList();
    return Scaffold(
      appBar: AppBar(title: Text(_title(widget.mod, st.ar))),
      floatingActionButton: Api.I.can('cus.manage') ? FloatingActionButton(onPressed: () => open(null), child: const Icon(Icons.add)) : null,
      body: RefreshIndicator(onRefresh: load, child: ListView(children: [
        if (err.isNotEmpty) Pad(child: Text(err, style: const TextStyle(color: kDanger))),
        if (!busy && rows.isEmpty) EmptyText(st.t('cus.none')),
        for (final r in rows)
          Pad(child: Card(child: ListTile(
            title: Text('${r['code'] ?? ''}', style: const TextStyle(fontWeight: FontWeight.w600)),
            subtitle: Text([for (final f in cols) '${_label(f, st.ar)}: ${(r['data'] is Map ? (r['data'] as Map)[f['key']] : null) ?? ''}'].join('\n')),
            onTap: () => open(r),
          ))),
      ])),
    );
  }
}

class CustomFormScreen extends StatefulWidget {
  const CustomFormScreen({super.key, required this.mod, this.rec});
  final Map<String, dynamic> mod;
  final Map<String, dynamic>? rec;
  @override
  State<CustomFormScreen> createState() => _CustomFormScreenState();
}

class _CustomFormScreenState extends State<CustomFormScreen> {
  late Map<String, dynamic> data;
  final ctrl = <String, TextEditingController>{};
  String err = '';
  bool busy = false;

  @override
  void initState() {
    super.initState();
    data = widget.rec == null ? <String, dynamic>{} : Map<String, dynamic>.from((widget.rec!['data'] as Map?) ?? {});
    for (final f in _fields(widget.mod)) {
      if (f['type'] != 'checkbox' && f['type'] != 'select') ctrl['${f['key']}'] = TextEditingController(text: '${data['${f['key']}'] ?? ''}');
    }
  }

  Future<void> save() async {
    final st = context.read<AppState>();
    final body = Map<String, dynamic>.from(data);
    for (final f in _fields(widget.mod)) {
      final k = '${f['key']}';
      if (ctrl.containsKey(k)) body[k] = f['type'] == 'number' && ctrl[k]!.text.trim().isNotEmpty ? (num.tryParse(ctrl[k]!.text.trim()) ?? ctrl[k]!.text) : ctrl[k]!.text;
      if (f['required'] == true && f['type'] != 'checkbox' && '${body[k] ?? ''}'.trim().isEmpty) { setState(() => err = st.t('cus.required')); return; }
    }
    setState(() { busy = true; err = ''; });
    try {
      if (widget.rec == null) { await Api.I.cusAdd('${widget.mod['key']}', body); } else { await Api.I.cusSave('${widget.mod['key']}', '${widget.rec!['id']}', body); }
      if (mounted) Navigator.pop(context, true);
    } catch (x) {
      if (mounted) setState(() { err = x.toString(); busy = false; });
    }
  }

  Future<void> remove() async {
    final st = context.read<AppState>();
    final ok = await showDialog<bool>(context: context, builder: (c) => AlertDialog(title: Text(st.t('erp.confirmDelete')), actions: [
      TextButton(onPressed: () => Navigator.pop(c, false), child: Text(st.t('common.cancel'))),
      TextButton(onPressed: () => Navigator.pop(c, true), child: Text(st.t('erp.delete'))),
    ]));
    if (ok != true) return;
    try { await Api.I.cusRemove('${widget.mod['key']}', '${widget.rec!['id']}'); if (mounted) Navigator.pop(context, true); } catch (x) { if (mounted) setState(() => err = x.toString()); }
  }

  @override
  Widget build(BuildContext context) {
    final st = context.watch<AppState>();
    final editable = Api.I.can('cus.manage');
    return Scaffold(
      appBar: AppBar(title: Text(widget.rec == null ? st.t('cus.new') : '${widget.rec!['code'] ?? ''}')),
      body: ListView(padding: const EdgeInsets.all(16), children: [
        for (final f in _fields(widget.mod))
          if (f['type'] == 'checkbox')
            SwitchListTile(title: Text(_label(f, st.ar)), value: data['${f['key']}'] == true, onChanged: editable ? (v) => setState(() => data['${f['key']}'] = v) : null)
          else if (f['type'] == 'select')
            DropdownButtonFormField<String>(
              decoration: InputDecoration(labelText: _label(f, st.ar) + (f['required'] == true ? ' *' : '')),
              value: ((f['options'] as List?) ?? []).map((e) => '$e').contains('${data['${f['key']}'] ?? ''}') ? '${data['${f['key']}']}' : null,
              items: [for (final o in (f['options'] as List?) ?? []) DropdownMenuItem(value: '$o', child: Text('$o'))],
              onChanged: editable ? (v) => setState(() => data['${f['key']}'] = v) : null)
          else
            TextField(
              controller: ctrl['${f['key']}'], enabled: editable, maxLines: f['type'] == 'textarea' ? 3 : 1,
              keyboardType: f['type'] == 'number' ? TextInputType.number : f['type'] == 'email' ? TextInputType.emailAddress : f['type'] == 'phone' ? TextInputType.phone : TextInputType.text,
              decoration: InputDecoration(labelText: _label(f, st.ar) + (f['required'] == true ? ' *' : ''), hintText: f['type'] == 'date' ? 'yyyy-MM-dd' : null)),
        if (err.isNotEmpty) Padding(padding: const EdgeInsets.only(top: 8), child: Text(err, style: const TextStyle(color: kDanger))),
        const SizedBox(height: 12),
        if (editable) FilledButton(onPressed: busy ? null : save, child: Text(st.t('erp.save'))),
        if (editable && widget.rec != null) Padding(padding: const EdgeInsets.only(top: 8), child: FilledButton(style: FilledButton.styleFrom(backgroundColor: kDanger), onPressed: remove, child: Text(st.t('erp.delete')))),
      ]),
    );
  }
}
