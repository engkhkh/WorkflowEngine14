import React, { useEffect, useMemo, useState } from 'react';
import { ScrollView, Switch, Text, TouchableOpacity, View } from 'react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { useApp } from '../ctx';
import { Card, Screen, colors } from '../ui';
import { allowReminders, cancelReminders, scheduleReminders } from '../prayerNotify';
import { PRAYERS, SPEC, defaultHanafi, defaultMethod, nextPrayer, prayerDay, civilDate, qibla } from '../prayer';

const KEY = 'prayer.place';
const RKEY = 'prayer.remind';
const pad = (n: number) => String(n).padStart(2, '0');

/** Today's prayer times for a chosen city (same algorithm as the portal), the next prayer, and the Qibla bearing. */
export default function Prayer({ navigation }: any) {
  const { t } = useApp();
  const countries: string[] = useMemo(() => Object.keys(SPEC.cities), []);
  const [cc, setCc] = useState('SA');
  const [ci, setCi] = useState(2);
  const [now, setNow] = useState(Date.now());
  const [remind, setRemind] = useState(false);
  navigation.setOptions({ title: t('more.prayer') });
  useEffect(() => { AsyncStorage.getItem(KEY).then(v => { if (v) { try { const s = JSON.parse(v); if (SPEC.cities[s.cc]) { setCc(s.cc); setCi(Math.min(s.ci, SPEC.cities[s.cc].length - 1)); } } catch { /* keep defaults */ } } }); }, []);
  const sync = (on: boolean, c: string, i: number) => { if (!on) { cancelReminders(); return; } scheduleReminders(c, i, p => t('pr.' + p), t('pr.time'), defaultMethod(c), defaultHanafi(c)).catch(() => {}); };
  useEffect(() => { AsyncStorage.getItem(RKEY).then(v => { if (v === '1') { setRemind(true); } }); }, []);
  useEffect(() => { sync(remind, cc, ci); /* eslint-disable-next-line react-hooks/exhaustive-deps */ }, [remind, cc, ci]);
  const toggle = async (on: boolean) => { if (on && !(await allowReminders())) return; setRemind(on); AsyncStorage.setItem(RKEY, on ? '1' : '0'); };
  useEffect(() => { const h = setInterval(() => setNow(Date.now()), 30000); return () => clearInterval(h); }, []);
  const pick = (c: string, i: number) => { setCc(c); setCi(i); AsyncStorage.setItem(KEY, JSON.stringify({ cc: c, ci: i })); };

  const list: any[] = SPEC.cities[cc] ?? [];
  const city = list[Math.min(ci, list.length - 1)];
  const place = { lat: city[1], lng: city[2] };
  const tzName: string = city[3];
  const o = { method: defaultMethod(cc), hanafi: defaultHanafi(cc) };
  const [y, m, d] = civilDate(now, tzName);
  const day = prayerDay(y, m, d, place, tzName, o);
  const [np, at] = nextPrayer(now, place, tzName, o);
  const fmt = (ms: number | null) => { if (ms == null) return '--:--'; const x = new Date(ms + day.tz * 3600000); return `${pad(x.getUTCHours())}:${pad(x.getUTCMinutes())}`; };
  const mins = Math.max(0, Math.round((at - now) / 60000));
  const [bearing, km] = qibla(place.lat, place.lng);

  const chip = (label: string, on: boolean, onPress: () => void, key: string) => (
    <TouchableOpacity key={key} onPress={onPress} style={{ paddingHorizontal: 12, paddingVertical: 7, borderRadius: 16, backgroundColor: on ? colors.primary : '#e5e7eb', marginRight: 6, marginBottom: 6 }}>
      <Text style={{ color: on ? '#fff' : colors.text }}>{label}</Text>
    </TouchableOpacity>
  );

  return (
    <Screen>
      <ScrollView contentContainerStyle={{ padding: 14, gap: 10 }}>
        <Card>
          <Text style={{ color: colors.dim }}>{t('pr.next')}</Text>
          <Text style={{ fontSize: 26, fontWeight: '700', color: colors.primary }}>{t('pr.' + np)}  {fmt(at)}</Text>
          <Text style={{ color: colors.dim }}>{t('pr.in')} {Math.floor(mins / 60)}:{pad(mins % 60)}</Text>
        </Card>
        <Card>
          {PRAYERS.map(p => (
            <View key={p} style={{ flexDirection: 'row', justifyContent: 'space-between', paddingVertical: 6, opacity: p === np ? 1 : 0.85 }}>
              <Text style={{ color: colors.text, fontWeight: p === np ? '700' : '400' }}>{t('pr.' + p)}</Text>
              <Text style={{ color: colors.text, fontWeight: '700' }}>{fmt(day.at[p])}</Text>
            </View>
          ))}
        </Card>
        <Card><View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' }}><Text style={{ color: colors.text }}>{t('pr.remind')}</Text><Switch value={remind} onValueChange={toggle} /></View></Card>
        <Card>
          <Text style={{ color: colors.dim }}>{t('pr.qibla')}</Text>
          <Text style={{ fontSize: 22, fontWeight: '700', color: colors.text }}>{Math.round(bearing)}° {t('pr.fromNorth')}</Text>
          <Text style={{ color: colors.dim }}>{t('pr.kaaba')}: {Math.round(km)} km</Text>
        </Card>
        <Card>
          <Text style={{ color: colors.dim, marginBottom: 6 }}>{t('pr.country')}</Text>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap' }}>{countries.map(c => chip(c, c === cc, () => pick(c, 0), c))}</View>
          <Text style={{ color: colors.dim, marginVertical: 6 }}>{t('pr.city')}</Text>
          <View style={{ flexDirection: 'row', flexWrap: 'wrap' }}>{list.map((c, i) => chip(c[0], i === ci, () => pick(cc, i), c[0]))}</View>
        </Card>
      </ScrollView>
    </Screen>
  );
}
