import React, { useEffect, useState } from 'react';
import { Image, ScrollView, Text, View } from 'react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { useApp } from '../ctx';
import { Btn, Card, Screen, colors } from '../ui';
import { SPEC } from '../prayer';

const MF = SPEC.mushaf;
const clamp = (p: number) => Math.min(MF.pages, Math.max(1, p));
const surahOf = (p: number) => { let n = 1; MF.surahStart.forEach((s: number, i: number) => { if (s <= p) n = i + 1; }); return n; };
const juzOf = (p: number) => { let n = 1; MF.juzStart.forEach((s: number, i: number) => { if (s <= p) n = i + 1; }); return n; };

/** Mushaf page viewer: page images are loaded online (same source as the desktop apps); the last page and a bookmark are remembered. */
export default function Quran({ navigation }: any) {
  const { t } = useApp();
  const [page, setPage] = useState(1);
  const [mark, setMark] = useState<number | null>(null);
  const [panel, setPanel] = useState<'' | 'surah' | 'juz'>('');
  navigation.setOptions({ title: t('more.quran') });
  useEffect(() => { AsyncStorage.multiGet(['quran.page', 'quran.mark']).then(r => { if (r[0][1]) setPage(clamp(Number(r[0][1]))); if (r[1][1]) setMark(Number(r[1][1])); }); }, []);
  const go = (p: number) => { const c = clamp(p); setPage(c); setPanel(''); AsyncStorage.setItem('quran.page', String(c)); };
  const setBookmark = () => { setMark(page); AsyncStorage.setItem('quran.mark', String(page)); };
  const uri = `${MF.base.replace(/\/+$/, '')}/${String(page).padStart(3, '0')}.png`;
  const sName = MF.surahAr[surahOf(page) - 1];

  return (
    <Screen>
      <ScrollView contentContainerStyle={{ padding: 10, gap: 8 }}>
        <Card>
          <Text style={{ color: colors.text, fontWeight: '700' }}>{t('qr.surah')} {sName} · {t('qr.juz')} {juzOf(page)} · {t('qr.page')} {page}/{MF.pages}</Text>
          <View style={{ flexDirection: 'row', gap: 6, marginTop: 6, flexWrap: 'wrap' }}>
            <Btn title={t('qr.surah')} kind="ghost" onPress={() => setPanel(panel === 'surah' ? '' : 'surah')} />
            <Btn title={t('qr.juz')} kind="ghost" onPress={() => setPanel(panel === 'juz' ? '' : 'juz')} />
            <Btn title={t('qr.bookmark')} kind="ghost" onPress={setBookmark} />
            {mark ? <Btn title={`${t('qr.goBookmark')} (${mark})`} kind="ghost" onPress={() => go(mark)} /> : null}
          </View>
        </Card>
        {panel === 'surah' ? <Card>{MF.surahAr.map((n: string, i: number) => <Text key={i} onPress={() => go(MF.surahStart[i])} style={{ paddingVertical: 7, color: colors.text }}>{i + 1}. {n}</Text>)}</Card> : null}
        {panel === 'juz' ? <Card>{MF.juzAr.map((n: string, i: number) => <Text key={i} onPress={() => go(MF.juzStart[i])} style={{ paddingVertical: 7, color: colors.text }}>{i + 1}. {n}</Text>)}</Card> : null}
        <Image source={{ uri }} style={{ width: '100%', aspectRatio: 0.68, backgroundColor: '#fff' }} resizeMode="contain" />
        <Text style={{ color: colors.dim, textAlign: 'center', fontSize: 12 }}>{t('qr.offline')}</Text>
        <View style={{ flexDirection: 'row', justifyContent: 'space-between' }}>
          <Btn title={t('qr.next')} onPress={() => go(page + 1)} disabled={page >= MF.pages} />
          <Btn title={t('qr.prev')} kind="ghost" onPress={() => go(page - 1)} disabled={page <= 1} />
        </View>
      </ScrollView>
    </Screen>
  );
}
