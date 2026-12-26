import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import 'package:shared_preferences/shared_preferences.dart';
import '../app_state.dart';
import '../prayer.dart';
import '../ui.dart';

/// Mushaf page viewer: page images are loaded online (same source as the desktop apps); the last page and a bookmark are remembered.
class QuranScreen extends StatefulWidget {
  const QuranScreen({super.key});
  @override
  State<QuranScreen> createState() => _QuranScreenState();
}

class _QuranScreenState extends State<QuranScreen> {
  Map<String, dynamic>? mf;
  int page = 1;
  int? mark;
  String panel = '';

  @override
  void initState() {
    super.initState();
    _init();
  }

  Future<void> _init() async {
    final s = await PrayerSpec.load();
    final prefs = await SharedPreferences.getInstance();
    if (!mounted) return;
    setState(() {
      mf = s.raw['mushaf'] as Map<String, dynamic>;
      page = (prefs.getInt('quran.page') ?? 1).clamp(1, mf!['pages'] as int);
      mark = prefs.getInt('quran.mark');
    });
  }

  int _of(List starts) {
    var n = 1;
    for (var i = 0; i < starts.length; i++) {
      if ((starts[i] as int) <= page) n = i + 1;
    }
    return n;
  }

  Future<void> _go(int p) async {
    final c = p.clamp(1, mf!['pages'] as int);
    setState(() { page = c; panel = ''; });
    (await SharedPreferences.getInstance()).setInt('quran.page', c);
  }

  Future<void> _mark() async {
    setState(() => mark = page);
    (await SharedPreferences.getInstance()).setInt('quran.mark', page);
  }

  @override
  Widget build(BuildContext context) {
    final st = context.watch<AppState>();
    final m = mf;
    if (m == null) return Scaffold(appBar: AppBar(title: Text(st.t('more.quran'))), body: const Center(child: CircularProgressIndicator()));
    final pages = m['pages'] as int;
    final surahs = (m['surahAr'] as List).cast<String>(), juz = (m['juzAr'] as List).cast<String>();
    final url = '${(m['base'] as String).replaceAll(RegExp(r'/+$'), '')}/${page.toString().padLeft(3, '0')}.png';
    Widget list(List<String> names, List starts) => Card(child: Column(children: [
          for (var i = 0; i < names.length; i++) ListTile(dense: true, title: Text('${i + 1}. ${names[i]}'), onTap: () => _go(starts[i] as int)),
        ]));
    return Scaffold(
      appBar: AppBar(title: Text(st.t('more.quran'))),
      body: ListView(padding: const EdgeInsets.all(10), children: [
        Card(child: Padding(padding: const EdgeInsets.all(12), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text('${st.t('qr.surah')} ${surahs[_of(m['surahStart'] as List) - 1]} · ${st.t('qr.juz')} ${_of(m['juzStart'] as List)} · ${st.t('qr.page')} $page/$pages', style: const TextStyle(fontWeight: FontWeight.w700)),
          const SizedBox(height: 6),
          Wrap(spacing: 6, children: [
            OutlinedButton(onPressed: () => setState(() => panel = panel == 'surah' ? '' : 'surah'), child: Text(st.t('qr.surah'))),
            OutlinedButton(onPressed: () => setState(() => panel = panel == 'juz' ? '' : 'juz'), child: Text(st.t('qr.juz'))),
            OutlinedButton(onPressed: _mark, child: Text(st.t('qr.bookmark'))),
            if (mark != null) OutlinedButton(onPressed: () => _go(mark!), child: Text('${st.t('qr.goBookmark')} ($mark)')),
          ]),
        ]))),
        if (panel == 'surah') list(surahs, m['surahStart'] as List),
        if (panel == 'juz') list(juz, m['juzStart'] as List),
        const SizedBox(height: 6),
        Container(
          color: Colors.white,
          child: Image.network(url, fit: BoxFit.contain, errorBuilder: (_, __, ___) => Padding(padding: const EdgeInsets.all(24), child: Text(st.t('qr.offline'), textAlign: TextAlign.center)),
              loadingBuilder: (_, child, p) => p == null ? child : const Padding(padding: EdgeInsets.all(40), child: Center(child: CircularProgressIndicator()))),
        ),
        const SizedBox(height: 8),
        Row(mainAxisAlignment: MainAxisAlignment.spaceBetween, children: [
          FilledButton(onPressed: page < pages ? () => _go(page + 1) : null, child: Text(st.t('qr.next'))),
          OutlinedButton(onPressed: page > 1 ? () => _go(page - 1) : null, child: Text(st.t('qr.prev'))),
        ]),
      ]),
    );
  }
}
