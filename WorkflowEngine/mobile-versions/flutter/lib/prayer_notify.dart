import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:timezone/timezone.dart' as tz;
import 'prayer.dart';

/// Local prayer reminders: schedules the next two days of prayers (sunrise excluded) and is re-run whenever the screen opens or the city changes.
class PrayerNotify {
  static final _plugin = FlutterLocalNotificationsPlugin();
  static bool _ready = false;

  static Future<void> _init() async {
    if (_ready) return;
    await _plugin.initialize(const InitializationSettings(android: AndroidInitializationSettings('@mipmap/ic_launcher'), iOS: DarwinInitializationSettings(requestAlertPermission: false, requestSoundPermission: false)));
    _ready = true;
  }

  /// Asks for the notification permission; false when the user refuses.
  static Future<bool> allow() async {
    await _init();
    final a = await _plugin.resolvePlatformSpecificImplementation<AndroidFlutterLocalNotificationsPlugin>()?.requestNotificationsPermission();
    final i = await _plugin.resolvePlatformSpecificImplementation<IOSFlutterLocalNotificationsPlugin>()?.requestPermissions(alert: true, sound: true);
    return (a ?? i ?? true);
  }

  static Future<void> cancel() async {
    await _init();
    await _plugin.cancelAll();
  }

  static Future<void> schedule(PrayerSpec s, double lat, double lng, String tzName, String method, bool hanafi, String Function(String) name, String prefix) async {
    await _init();
    await _plugin.cancelAll();
    final now = DateTime.now().millisecondsSinceEpoch;
    final (y, m, d) = civilDate(now, tzName);
    var id = 1;
    for (var k = 0; k < 2; k++) {
      final dt = DateTime.utc(y, m, d + k);
      final day = prayerDay(s, dt.year, dt.month, dt.day, lat, lng, tzName, method: method, hanafi: hanafi);
      for (final p in s.prayers) {
        final at = day.at[p];
        if (p == 'sunrise' || at == null || at <= now) continue;
        await _plugin.zonedSchedule(
          id++, name(p), '$prefix ${name(p)}', tz.TZDateTime.fromMillisecondsSinceEpoch(tz.UTC, at),
          const NotificationDetails(
              android: AndroidNotificationDetails('prayer', 'Prayer times', importance: Importance.high, priority: Priority.high),
              iOS: DarwinNotificationDetails()),
          androidScheduleMode: AndroidScheduleMode.inexactAllowWhileIdle,
          uiLocalNotificationDateInterpretation: UILocalNotificationDateInterpretation.absoluteTime,
        );
      }
    }
  }
}
