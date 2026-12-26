import React from 'react';
import { Text, View } from 'react-native';
import { useApp } from '../ctx';
import { LANGS } from '../i18n';
import { can, getSession } from '../api';
import { Btn, Card, Screen, colors } from '../ui';

export default function More({ navigation }: any) {
  const { t, session, lang, setLang, signOut } = useApp();
  return (
    <Screen>
      <Card>
        <Text style={{ color: colors.dim }}>{t('more.signedInAs')}</Text>
        <Text style={{ fontWeight: '700', fontSize: 17, color: colors.text }}>{session?.displayName}</Text>
        <Text style={{ color: colors.dim }}>{session?.username} · {session?.role}</Text>
        {session?.tenantName ? <Text style={{ color: colors.dim }}>{t('more.workspace')}: {session.tenantName}</Text> : null}
      </Card>
      {can('cal.view') || can('cus.view') ? (
        <Card>
          <Text style={{ color: colors.dim, marginBottom: 6 }}>{t('more.apps')}</Text>
          <Btn title={t('more.quran')} kind="ghost" onPress={() => navigation.navigate('Quran')} />
          <Btn title={t('more.prayer')} kind="ghost" onPress={() => navigation.navigate('Prayer')} />
          <Btn title={t('more.reports')} kind="ghost" onPress={() => navigation.navigate('Reports')} />
          {can('cal.view') ? <Btn title={t('more.calendar')} kind="ghost" onPress={() => navigation.navigate('Calendar')} /> : null}
          {can('cus.view') ? <Btn title={t('more.custom')} kind="ghost" onPress={() => navigation.navigate('CustomModules')} /> : null}
        </Card>
      ) : null}
      <Card>
        <Text style={{ color: colors.dim, marginBottom: 6 }}>{t('more.language')}</Text>
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
          {LANGS.map(l => <View key={l.code} style={{ minWidth: '30%' }}><Btn title={l.name} kind={lang === l.code ? 'primary' : 'ghost'} onPress={() => setLang(l.code)} /></View>)}
        </View>
      </Card>
      <Card><Text style={{ color: colors.dim }}>{t('more.server')}</Text><Text>{getSession()?.server}</Text></Card>
      <View style={{ padding: 14 }}><Btn title={t('more.signout')} kind="danger" onPress={signOut} /></View>
    </Screen>
  );
}
