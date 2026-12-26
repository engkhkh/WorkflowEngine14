import React, { useCallback, useState } from 'react';
import { RefreshControl, ScrollView, Text, View } from 'react-native';
import { useFocusEffect } from '@react-navigation/native';
import { WfInstance, WfTask, instances, tasks } from '../api';
import { useApp } from '../ctx';
import { Card, ErrorText, Screen, colors } from '../ui';

const count = (xs: string[]) => { const m: Record<string, number> = {}; xs.forEach(x => { m[x] = (m[x] ?? 0) + 1; }); return Object.entries(m).sort((a, b) => b[1] - a[1]).slice(0, 10); };

/** Process reports built from the workflow instances and the user's open tasks. */
export default function Reports({ navigation }: any) {
  const { t } = useApp();
  const [inst, setInst] = useState<WfInstance[]>([]);
  const [tk, setTk] = useState<WfTask[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  navigation.setOptions({ title: t('more.reports') });
  const load = useCallback(async () => {
    setBusy(true); setErr('');
    try { const [i, k] = await Promise.all([instances(), tasks()]); setInst(i); setTk(k); } catch (e: any) { setErr(String(e?.message ?? t('common.error'))); }
    setBusy(false);
  }, [t]);
  useFocusEffect(useCallback(() => { load(); }, [load]));

  const section = (key: string, rows: [string, number][]) => {
    const max = rows.length ? rows[0][1] : 0;
    return (
      <Card key={key}>
        <Text style={{ fontWeight: '700', marginBottom: 6, color: colors.text }}>{t(key)}</Text>
        {rows.length === 0 ? <Text style={{ color: colors.dim }}>{t('rep.none')}</Text> : null}
        {rows.map(([label, n]) => (
          <View key={label} style={{ flexDirection: 'row', alignItems: 'center', paddingVertical: 5 }}>
            <Text style={{ flex: 4, color: colors.text }} numberOfLines={1}>{label}</Text>
            <View style={{ flex: 5, height: 7, backgroundColor: '#e5e7eb', borderRadius: 6, marginHorizontal: 8 }}>
              <View style={{ width: `${max ? (n / max) * 100 : 0}%`, height: 7, borderRadius: 6, backgroundColor: colors.primary }} />
            </View>
            <Text style={{ fontWeight: '700', color: colors.text }}>{n}</Text>
          </View>
        ))}
      </Card>
    );
  };

  return (
    <Screen>
      <ScrollView refreshControl={<RefreshControl refreshing={busy} onRefresh={load} />} contentContainerStyle={{ padding: 14, gap: 10 }}>
        {err ? <ErrorText text={err} /> : null}
        <Card><View style={{ flexDirection: 'row', justifyContent: 'space-between' }}><Text style={{ color: colors.text }}>{t('rep.total')}</Text><Text style={{ fontWeight: '700', fontSize: 18, color: colors.text }}>{inst.length}</Text></View></Card>
        {section('rep.byStatus', count(inst.map(i => i.status)))}
        {section('rep.byProcess', count(inst.map(i => i.definitionName)))}
        {section('rep.bottleneck', count(tk.map(x => x.nodeName)))}
      </ScrollView>
    </Screen>
  );
}
