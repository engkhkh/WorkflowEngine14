import 'dart:async';
import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import 'package:shared_preferences/shared_preferences.dart';
import '../app_state.dart';
import '../prayer.dart';
import '../prayer_notify.dart';
import '../ui.dart';

/// Today's prayer times for a chosen city (same algorithm as the portal), the next prayer and the Qibla bearing.
class PrayerScreen extends StatefulWidget {
  const PrayerScreen({super.key});
  @override
  State<PrayerScreen> createState() => _PrayerScreenState();
}

class _PrayerScreenState extends State<PrayerScreen> {
  PrayerSpec? spec;
  String cc = 'SA';
  int ci = 2;
  int now = DateTime.now().millisecondsSinceEpoch;
  Timer? timer;
  bool remind = false;

  @override
  void initState() {
    super.initState();
    _init();
    timer = Timer.periodic(const Duration(seconds: 30), (_) { if (mounted) setState(() => now = DateTime.now().millisecondsSinceEpoch); });
  }

  @override
  void dispose() {
    timer?.cancel();
    super.dispose();
  }

  Future<void> _init() async {
    final s = await PrayerSpec.load();
    final prefs = await SharedPreferences.getInstance();
    final saved = prefs.getString('prayer.cc');
    final idx = prefs.getInt('prayer.ci');
    remind = prefs.getBool('prayer.remind') ?? false;
    if (!mounted) return;
    setState(() {
      spec = s;
      if (saved != null && s.cities.containsKey(saved)) {
        cc = saved;
        ci = (idx ?? 0).clamp(0, (s.cities[saved] as List).length - 1);
      }
    });
    if (remind) await _sync();
  }

  Future<void> _pick(String c, int i) async {
    setState(() { cc = c; ci = i; });
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString('prayer.cc', c);
    await prefs.setInt('prayer.ci', i);
    await _sync();
  }

  /// (Re)schedules the reminders for the selected city, or clears them when switched off.
  Future<void> _sync() async {
    final s = spec;
    if (s == null) return;
    if (!remind) { await PrayerNotify.cancel(); return; }
    final list = s.cities[cc] as List;
    final city = list[ci.clamp(0, list.length - 1)] as List;
    final st = context.read<AppState>();
    await PrayerNotify.schedule(s, (city[1] as num).toDouble(), (city[2] as num).toDouble(), city[3] as String, s.defaultMethod(cc), s.defaultHanafi(cc), (p) => st.t('pr.$p'), st.t('pr.time'));
  }

  Future<void> _toggle(bool on) async {
    if (on && !await PrayerNotify.allow()) return;
    setState(() => remind = on);
    final prefs = await SharedPreferences.getInstance();
    await prefs.setBool('prayer.remind', on);
    await _sync();
  }

  String _two(int n) => n.toString().padLeft(2, '0');

  @override
  Widget build(BuildContext context) {
    final st = context.watch<AppState>();
    final s = spec;
    if (s == null) return Scaffold(appBar: AppBar(title: Text(st.t('more.prayer'))), body: const Center(child: CircularProgressIndicator()));
    final list = s.cities[cc] as List;
    final city = list[ci.clamp(0, list.length - 1)] as List;
    final lat = (city[1] as num).toDouble(), lng = (city[2] as num).toDouble();
    final tzName = city[3] as String;
    final method = s.defaultMethod(cc);
    final hanafi = s.defaultHanafi(cc);
    final (y, m, d) = civilDate(now, tzName);
    final day = prayerDay(s, y, m, d, lat, lng, tzName, method: method, hanafi: hanafi);
    final (np, at) = nextPrayer(s, now, lat, lng, tzName, method: method, hanafi: hanafi);
    String fmt(int? ms) {
      if (ms == null) return '--:--';
      final x = DateTime.fromMillisecondsSinceEpoch(ms + (day.tz * 3600000).round(), isUtc: true);
      return '${_two(x.hour)}:${_two(x.minute)}';
    }

    final mins = ((at - now) / 60000).round().clamp(0, 1 << 30);
    final (bearing, km) = qibla(lat, lng);
    Widget chip(String label, bool on, VoidCallback f) => ChoiceChip(label: Text(label), selected: on, onSelected: (_) => f());
    return Scaffold(
      appBar: AppBar(title: Text(st.t('more.prayer'))),
      body: ListView(padding: const EdgeInsets.all(14), children: [
        Card(child: Padding(padding: const EdgeInsets.all(14), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(st.t('pr.next'), style: const TextStyle(color: kDim)),
          Text('${st.t('pr.$np')}  ${fmt(at)}', style: const TextStyle(fontSize: 26, fontWeight: FontWeight.w700, color: kPrimary)),
          Text('${st.t('pr.in')} ${mins ~/ 60}:${_two(mins % 60)}', style: const TextStyle(color: kDim)),
        ]))),
        Card(child: Padding(padding: const EdgeInsets.all(14), child: Column(children: [
          for (final p in s.prayers)
            Padding(padding: const EdgeInsets.symmetric(vertical: 6), child: Row(mainAxisAlignment: MainAxisAlignment.spaceBetween, children: [
              Text(st.t('pr.$p'), style: TextStyle(fontWeight: p == np ? FontWeight.w700 : FontWeight.w400)),
              Text(fmt(day.at[p]), style: const TextStyle(fontWeight: FontWeight.w700)),
            ])),
        ]))),
        Card(child: SwitchListTile(title: Text(st.t('pr.remind')), value: remind, onChanged: _toggle)),
        Card(child: Padding(padding: const EdgeInsets.all(14), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(st.t('pr.qibla'), style: const TextStyle(color: kDim)),
          Text('${bearing.round()}° ${st.t('pr.fromNorth')}', style: const TextStyle(fontSize: 22, fontWeight: FontWeight.w700)),
          Text('${st.t('pr.kaaba')}: ${km.round()} km', style: const TextStyle(color: kDim)),
        ]))),
        Card(child: Padding(padding: const EdgeInsets.all(14), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(st.t('pr.country'), style: const TextStyle(color: kDim)),
          const SizedBox(height: 6),
          Wrap(spacing: 6, runSpacing: 6, children: [for (final c in s.cities.keys) chip(c, c == cc, () => _pick(c, 0))]),
          const SizedBox(height: 10),
          Text(st.t('pr.city'), style: const TextStyle(color: kDim)),
          const SizedBox(height: 6),
          Wrap(spacing: 6, runSpacing: 6, children: [for (var i = 0; i < list.length; i++) chip((list[i] as List)[0] as String, i == ci, () => _pick(cc, i))]),
        ]))),
      ]),
    );
  }
}
