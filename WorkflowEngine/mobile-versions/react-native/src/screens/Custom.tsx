import React, { useCallback, useState } from 'react';
import { Alert, FlatList, RefreshControl, ScrollView, Switch, Text, View } from 'react-native';
import { useFocusEffect } from '@react-navigation/native';
import { CusField, CusModule, CusRecord, can, cusAdd, cusModules, cusRecords, cusRemove, cusSave } from '../api';
import { useApp } from '../ctx';
import { Btn, Card, Empty, ErrorText, Field, Screen, colors } from '../ui';

const title = (m: CusModule, lang: string) => (lang === 'ar' && m.def.titleAr ? m.def.titleAr : m.def.title);
const label = (f: CusField, lang: string) => (lang === 'ar' && f.labelAr ? f.labelAr : f.label);

/** Custom modules designed in the portal: the list of modules, a module's records and a form generated from its fields. */
export function CustomModules({ navigation }: any) {
  const { t, lang } = useApp();
  const [mods, setMods] = useState<CusModule[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  navigation.setOptions({ title: t('more.custom') });
  const load = useCallback(async () => { setBusy(true); setErr(''); try { setMods(await cusModules()); } catch (e: any) { setErr(String(e?.message ?? t('common.error'))); } setBusy(false); }, [t]);
  useFocusEffect(useCallback(() => { load(); }, [load]));
  return (
    <Screen>
      <ErrorText text={err} />
      <FlatList data={mods} keyExtractor={m => m.key} refreshControl={<RefreshControl refreshing={busy} onRefresh={load} />}
        ListEmptyComponent={busy ? null : <Empty text={t('cus.noModules')} />}
        renderItem={({ item }) => <Card onPress={() => navigation.navigate('CustomList', { mod: item })}><Text style={{ fontWeight: '600', color: colors.text }}>{title(item, lang)}</Text></Card>} />
    </Screen>
  );
}

export function CustomList({ route, navigation }: any) {
  const { t, lang } = useApp();
  const mod = route.params.mod as CusModule;
  const [rows, setRows] = useState<CusRecord[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  navigation.setOptions({ title: title(mod, lang) });
  const load = useCallback(async () => { setBusy(true); setErr(''); try { setRows(await cusRecords(mod.key)); } catch (e: any) { setErr(String(e?.message ?? t('common.error'))); } setBusy(false); }, [mod.key, t]);
  useFocusEffect(useCallback(() => { load(); }, [load]));
  const cols = mod.def.fields.slice(0, 2);
  return (
    <Screen>
      <View style={{ paddingHorizontal: 14, paddingTop: 10 }}>
        {can('cus.manage') ? <Btn title={'+ ' + t('cus.new')} onPress={() => navigation.navigate('CustomForm', { mod })} /> : null}
        <ErrorText text={err} />
      </View>
      <FlatList data={rows} keyExtractor={r => r.id} refreshControl={<RefreshControl refreshing={busy} onRefresh={load} />}
        ListEmptyComponent={busy ? null : <Empty text={t('cus.none')} />}
        renderItem={({ item }) => (
          <Card onPress={() => navigation.navigate('CustomForm', { mod, rec: item })}>
            <Text style={{ fontWeight: '600', color: colors.text }}>{item.code}</Text>
            {cols.map(f => <Text key={f.key} style={{ color: colors.dim, marginTop: 2 }}>{label(f, lang)}: {String(item.data?.[f.key] ?? '')}</Text>)}
          </Card>
        )} />
    </Screen>
  );
}

export function CustomForm({ route, navigation }: any) {
  const { t, lang } = useApp();
  const { mod, rec } = route.params as { mod: CusModule; rec?: CusRecord };
  const editable = can('cus.manage');
  const [data, setData] = useState<Record<string, any>>(rec?.data ?? {});
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  navigation.setOptions({ title: rec ? rec.code : t('cus.new') });
  const set = (k: string, v: any) => setData({ ...data, [k]: v });
  const save = async () => {
    for (const f of mod.def.fields) if (f.required && f.type !== 'checkbox' && String(data[f.key] ?? '').trim() === '') { setErr(t('cus.required')); return; }
    setBusy(true); setErr('');
    const body: Record<string, any> = { ...data };
    for (const f of mod.def.fields) if (f.type === 'number' && body[f.key] !== undefined && body[f.key] !== '') body[f.key] = Number(body[f.key]);
    try { if (rec) await cusSave(mod.key, rec.id, body); else await cusAdd(mod.key, body); navigation.goBack(); }
    catch (e: any) { setErr(String(e?.message ?? t('common.error'))); setBusy(false); }
  };
  const del = () => Alert.alert(t('erp.confirmDelete'), '', [{ text: t('common.cancel'), style: 'cancel' },
    { text: t('erp.delete'), style: 'destructive', onPress: async () => { try { await cusRemove(mod.key, rec!.id); navigation.goBack(); } catch (e: any) { setErr(String(e?.message ?? t('common.error'))); } } }]);
  return (
    <Screen>
      <ScrollView contentContainerStyle={{ padding: 16 }} keyboardShouldPersistTaps="handled">
        {mod.def.fields.map(f => f.type === 'checkbox' ? (
          <View key={f.key} style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', marginBottom: 12 }}>
            <Text style={{ color: colors.text }}>{label(f, lang)}</Text><Switch value={!!data[f.key]} disabled={!editable} onValueChange={v => set(f.key, v)} />
          </View>
        ) : f.type === 'select' ? (
          <View key={f.key} style={{ marginBottom: 12 }}>
            <Text style={{ color: colors.dim, fontSize: 12, marginBottom: 4 }}>{label(f, lang)}{f.required ? ' *' : ''}</Text>
            <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
              {(f.options ?? []).map(o => <View key={o}><Btn title={o} kind={data[f.key] === o ? 'primary' : 'ghost'} disabled={!editable} onPress={() => set(f.key, o)} /></View>)}
            </View>
          </View>
        ) : (
          <Field key={f.key} label={label(f, lang) + (f.required ? ' *' : '')} value={String(data[f.key] ?? '')} editable={editable} onChangeText={v => set(f.key, v)}
            multiline={f.type === 'textarea'} keyboardType={f.type === 'number' ? 'decimal-pad' : f.type === 'email' ? 'email-address' : f.type === 'phone' ? 'phone-pad' : 'default'}
            placeholder={f.type === 'date' ? 'yyyy-MM-dd' : undefined} autoCapitalize="none" />
        ))}
        <ErrorText text={err} />
        {editable ? <Btn title={t('erp.save')} onPress={save} disabled={busy} /> : null}
        {editable && rec ? <Btn title={t('erp.delete')} kind="danger" onPress={del} /> : null}
      </ScrollView>
    </Screen>
  );
}
