import * as Notifications from 'expo-notifications';
import { Platform } from 'react-native';
import { civilDate, prayerDay, PRAYERS, SPEC } from './prayer';

Notifications.setNotificationHandler({ handleNotification: async () => ({ shouldShowAlert: true, shouldPlaySound: true, shouldSetBadge: false }) });

/** Asks for the notification permission; false when the user refuses. */
export async function allowReminders(): Promise<boolean> {
  if (Platform.OS === 'android') await Notifications.setNotificationChannelAsync('prayer', { name: 'Prayer times', importance: Notifications.AndroidImportance.HIGH });
  const cur = await Notifications.getPermissionsAsync();
  if (cur.granted) return true;
  return (await Notifications.requestPermissionsAsync()).granted;
}

export const cancelReminders = () => Notifications.cancelAllScheduledNotificationsAsync();

/** Schedules the next two days of prayers (sunrise excluded); re-run whenever the screen opens or the city changes. */
export async function scheduleReminders(cc: string, ci: number, name: (p: string) => string, prefix: string, method: string, hanafi: boolean) {
  await Notifications.cancelAllScheduledNotificationsAsync();
  const city = SPEC.cities[cc][ci];
  const place = { lat: city[1], lng: city[2] }, tzName: string = city[3];
  const now = Date.now();
  const [y, m, d] = civilDate(now, tzName);
  for (let k = 0; k < 2; k++) {
    const dt = new Date(Date.UTC(y, m - 1, d + k));
    const day = prayerDay(dt.getUTCFullYear(), dt.getUTCMonth() + 1, dt.getUTCDate(), place, tzName, { method, hanafi });
    for (const p of PRAYERS) {
      const at = day.at[p];
      if (p === 'sunrise' || !at || at <= now) continue;
      await Notifications.scheduleNotificationAsync({
        content: { title: name(p), body: `${prefix} ${name(p)}` },
        trigger: { date: new Date(at), channelId: 'prayer' },
      });
    }
  }
}
