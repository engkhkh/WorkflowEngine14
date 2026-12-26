import 'package:flutter/material.dart';
import 'package:provider/provider.dart';
import '../api.dart';
import '../app_state.dart';
import '../ui.dart';
import 'calendar.dart';
import 'custom.dart';
import 'reports.dart';
import 'prayer_screen.dart';
import 'quran_screen.dart';

class MoreScreen extends StatelessWidget {
  const MoreScreen({super.key});
  @override
  Widget build(BuildContext context) {
    final st = context.watch<AppState>();
    final s = st.session;
    return ListView(padding: const EdgeInsets.all(14), children: [
      Card(child: ListTile(
        subtitle: Text(st.t('more.signedInAs')),
        title: Text(s?.displayName ?? '', style: const TextStyle(fontWeight: FontWeight.w700)),
        trailing: Text('${s?.username ?? ''} · ${s?.role ?? ''}', style: const TextStyle(color: kDim)),
      )),
      if ((s?.tenantName ?? '').isNotEmpty) Card(child: ListTile(title: Text(st.t('more.workspace')), trailing: Text(s!.tenantName!))),
      if (Api.I.can('cal.view'))
        Card(child: ListTile(title: Text(st.t('more.calendar')), trailing: const Icon(Icons.chevron_right),
            onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => const CalendarScreen())))),
      Card(child: ListTile(title: Text(st.t('more.quran')), trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => const QuranScreen())))),
      Card(child: ListTile(title: Text(st.t('more.prayer')), trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => const PrayerScreen())))),
      Card(child: ListTile(title: Text(st.t('more.reports')), trailing: const Icon(Icons.chevron_right),
          onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => const ReportsScreen())))),
      if (Api.I.can('cus.view'))
        Card(child: ListTile(title: Text(st.t('more.custom')), trailing: const Icon(Icons.chevron_right),
            onTap: () => Navigator.push(context, MaterialPageRoute(builder: (_) => const CustomModulesScreen())))),
      Card(child: Padding(padding: const EdgeInsets.all(12), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(st.t('more.language'), style: const TextStyle(color: kDim)),
        const SizedBox(height: 8),
        Wrap(spacing: 8, runSpacing: 8, children: [
          for (final l in AppState.languages)
            ChoiceChip(label: Text(l.$2), selected: st.lang == l.$1, onSelected: (_) => st.setLang(l.$1)),
        ]),
      ]))),
      Card(child: ListTile(title: Text(st.t('more.server')), subtitle: Text(Api.I.session?.server ?? ''))),
      const SizedBox(height: 8),
      FilledButton(style: FilledButton.styleFrom(backgroundColor: kDanger), onPressed: () => st.signOut(), child: Text(st.t('more.signout'))),
    ]);
  }
}
