import React, { useCallback, useState } from 'react';
import { Alert, FlatList, RefreshControl, ScrollView, Text, View } from 'react-native';
import { useFocusEffect } from '@react-navigation/native';
import { CalItem, calCreate, calEvents, calRemove, calToggle, calTodos, can } from '../api';
import { useApp } from '../ctx';
import { Btn, Card, Chip, Empty, ErrorText, Field, Screen, colors } from '../ui';

const pad = (n: number) => String(n).padStart(2, '0');
const fmt = (iso?: string | null) => { if (!iso) return ''; const d = new Date(iso); return isNaN(d.getTime()) ? '' : `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`; };
/** "yyyy-MM-dd HH:mm" in the phone's zone -> ISO (the server stores UTC) */
const toIso = (s: string) => { const m = s.trim().match(/^(\d{4})-(\d{2})-(\d{2})[ T](\d{2}):(\d{2})$/); if (!m) return null; const d = new Date(+m[1], +m[2] - 1, +m[3], +m[4], +m[5]); return isNaN(d.getTime()) ? null : d.toISOString(); };

/** Agenda of the next 30 days plus the to-do list; new events / to-dos; privileges cal.* are checked by the server. */
export default function Calendar({ navigation }: any) {
  const { t } = useApp();
  const [tab, setTab] = useState<'agenda' | 'todos'>('agenda');
  const [events, setEvents] = useState<CalItem[]>([]);
  const [todos, setTodos] = useState<CalItem[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  navigation.setOptions({ title: t('more.calendar') });

  const load = useCallback(async () => {
    setBusy(true); setErr('');
    try {
      const from = new Date(); from.setHours(0, 0, 0, 0); const to = new Date(from.getTime() + 30 * 86400000);
      const [e, td] = await Promise.all([calEvents(from, to), calTodos()]);
      setEvents(e.filter(x => x.kind !== 'todo').sort((a, b) => String(a.start).localeCompare(String(b.start)))); setTodos(td);
    } catch (e: any) { setErr(String(e?.message ?? t('common.error'))); }
    setBusy(false);
  }, [t]);
  useFocusEffect(useCallback(() => { load(); }, [load]));

  const toggle = async (id: string) => { try { await calToggle(id); await load(); } catch (e: any) { setErr(String(e?.message ?? t('common.error'))); } };
  const remove = (id: string) => Alert.alert(t('erp.confirmDelete'), '', [{ text: t('common.cancel'), style: 'cancel' },
    { text: t('erp.delete'), style: 'destructive', onPress: async () => { try { await calRemove(id); await load(); } catch (e: any) { setErr(String(e?.message ?? t('common.error'))); } } }]);

  return (
    <Screen>
      <View style={{ flexDirection: 'row', gap: 8, paddingHorizontal: 14, paddingTop: 10 }}>
        <View style={{ flex: 1 }}><Btn title={t('cal.agenda')} kind={tab === 'agenda' ? 'primary' : 'ghost'} onPress={() => setTab('agenda')} /></View>
        <View style={{ flex: 1 }}><Btn title={t('cal.todos')} kind={tab === 'todos' ? 'primary' : 'ghost'} onPress={() => setTab('todos')} /></View>
      </View>
      <View style={{ paddingHorizontal: 14 }}>
        {can('cal.manage') || can('cal.view') ? <Btn title={'+ ' + t(tab === 'agenda' ? 'cal.newEvent' : 'cal.newTodo')} onPress={() => navigation.navigate('CalendarForm', { kind: tab === 'agenda' ? 'event' : 'todo' })} /> : null}
        <ErrorText text={err} />
      </View>
      <FlatList data={tab === 'agenda' ? events : todos} keyExtractor={r => r.id} refreshControl={<RefreshControl refreshing={busy} onRefresh={load} />}
        ListEmptyComponent={busy ? null : <Empty text={t(tab === 'agenda' ? 'cal.none' : 'cal.noTodos')} />}
        renderItem={({ item }) => (
          <Card onPress={item.kind === 'todo' ? () => toggle(item.id) : undefined}>
            <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' }}>
              <Text style={{ fontWeight: '600', color: colors.text, flexShrink: 1, textDecorationLine: item.status === 'Done' ? 'line-through' : 'none' }}>{item.title}</Text>
              {item.kind === 'meeting' ? <Chip text={t('cal.meeting')} /> : item.status === 'Done' ? <Chip text="✓" color={colors.ok} /> : null}
            </View>
            {item.start ? <Text style={{ color: colors.dim, marginTop: 4 }}>{fmt(item.start)}{item.end ? ' → ' + fmt(item.end) : ''}</Text> : null}
            {item.data?.location ? <Text style={{ color: colors.dim }}>{item.data.location}</Text> : null}
            {item.kind === 'todo' ? <Text style={{ color: colors.dim, fontSize: 11, marginTop: 4 }}>{t('cal.toggleDone')}</Text> : null}
            <View style={{ alignItems: 'flex-end' }}><Btn title={t('erp.delete')} kind="ghost" onPress={() => remove(item.id)} /></View>
          </Card>
        )} />
    </Screen>
  );
}

export function CalendarForm({ route, navigation }: any) {
  const { t } = useApp();
  const kind = route.params.kind as 'event' | 'todo';
  const now = new Date(); now.setMinutes(0, 0, 0); now.setHours(now.getHours() + 1);
  const [title, setTitle] = useState('');
  const [start, setStart] = useState(fmt(now.toISOString()));
  const [end, setEnd] = useState(fmt(new Date(now.getTime() + 3600000).toISOString()));
  const [location, setLocation] = useState('');
  const [notes, setNotes] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  navigation.setOptions({ title: t(kind === 'event' ? 'cal.newEvent' : 'cal.newTodo') });

  const save = async () => {
    if (!title.trim()) { setErr(t('cus.required')); return; }
    const s = kind === 'event' || start.trim() ? toIso(start) : null; const e = kind === 'event' ? toIso(end) : null;
    if ((kind === 'event' || start.trim()) && !s) { setErr(t('cal.badTime')); return; }
    if (kind === 'event' && !e) { setErr(t('cal.badTime')); return; }
    setBusy(true); setErr('');
    try { await calCreate({ kind, title: title.trim(), start: s, end: e, notes, location }); navigation.goBack(); }
    catch (x: any) { setErr(String(x?.message ?? t('common.error'))); setBusy(false); }
  };
  return (
    <Screen>
      <ScrollView contentContainerStyle={{ padding: 16 }} keyboardShouldPersistTaps="handled">
        <Field label={t('cal.title')} value={title} onChangeText={setTitle} />
        <Field label={t('cal.start')} value={start} onChangeText={setStart} autoCapitalize="none" />
        {kind === 'event' ? <Field label={t('cal.end')} value={end} onChangeText={setEnd} autoCapitalize="none" /> : null}
        {kind === 'event' ? <Field label={t('cal.location')} value={location} onChangeText={setLocation} /> : null}
        <Field label={t('cal.notes')} value={notes} onChangeText={setNotes} multiline />
        <ErrorText text={err} />
        <Btn title={t('erp.save')} onPress={save} disabled={busy} />
      </ScrollView>
    </Screen>
  );
}
