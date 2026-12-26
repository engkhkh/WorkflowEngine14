// Prayer times (the "PrayTimes" astronomical algorithm): a port of the portal's prayer-times.ts, so every client shows the same minutes.
import 'dart:convert';
import 'dart:math' as math;
import 'package:flutter/services.dart' show rootBundle;
import 'package:timezone/data/latest.dart' as tzdata;
import 'package:timezone/timezone.dart' as tz;

class PrayerSpec {
  PrayerSpec(this.raw);
  final Map<String, dynamic> raw;
  static PrayerSpec? _i;
  static Future<PrayerSpec> load() async {
    if (_i != null) return _i!;
    tzdata.initializeTimeZones();
    _i = PrayerSpec(jsonDecode(await rootBundle.loadString('assets/muslim.json')) as Map<String, dynamic>);
    return _i!;
  }

  List<String> get prayers => (raw['prayers'] as List).cast<String>();
  Map<String, dynamic> get cities => raw['cities'] as Map<String, dynamic>;
  Map<String, dynamic> method(String? id) {
    final ms = (raw['methods'] as List).map((e) => Map<String, dynamic>.from(e as Map)).toList();
    return ms.firstWhere((m) => m['id'] == id, orElse: () => ms.first);
  }

  String defaultMethod(String cc) => ((raw['defaultMethod'] as Map)[cc.toUpperCase()] ?? 'mwl') as String;
  bool defaultHanafi(String cc) => (raw['hanafi'] as List).contains(cc.toUpperCase());
}

const double _r = math.pi / 180;
double _sin(double d) => math.sin(d * _r);
double _cos(double d) => math.cos(d * _r);
double _tan(double d) => math.tan(d * _r);
double _arcsin(double x) => (x >= -1 && x <= 1) ? math.asin(x) / _r : double.nan;
double _arccos(double x) => (x >= -1 && x <= 1) ? math.acos(x) / _r : double.nan;
double _arctan2(double y, double x) => math.atan2(y, x) / _r;
double _arccot(double x) => math.atan(1 / x) / _r;
double _fixAngle(double a) => a - 360 * (a / 360).floor();
double _fixHour(double a) => a.isNaN ? double.nan : a - 24 * (a / 24).floor();

double _julian(int y, int m, int d) {
  if (m <= 2) { y -= 1; m += 12; }
  final a = (y / 100).floor();
  final b = 2 - a + (a / 4).floor();
  return (365.25 * (y + 4716)).floor() + (30.6001 * (m + 1)).floor() + d + b - 1524.5;
}

(double, double) _sun(double jd) {
  final dd = jd - 2451545.0;
  final g = _fixAngle(357.529 + 0.98560028 * dd);
  final q = _fixAngle(280.459 + 0.98564736 * dd);
  final l = _fixAngle(q + 1.915 * _sin(g) + 0.020 * _sin(2 * g));
  final e = 23.439 - 0.00000036 * dd;
  final ra = _arctan2(_cos(e) * _sin(l), _cos(l)) / 15;
  return (_arcsin(_sin(e) * _sin(l)), q / 15 - _fixHour(ra));
}

/// Local hour of day (fractional) for each prayer on a civil date; tzh = UTC offset in hours.
Map<String, double> computeHours(PrayerSpec spec, int year, int month, int day, double lat, double lng, double tzh, {String? method, bool hanafi = false, String highLat = 'angle'}) {
  final m = spec.method(method);
  final jd = _julian(year, month, day) - lng / (15 * 24);
  double midDay(double t) => _fixHour(12 - _sun(jd + t).$2);
  double angleTime(double angle, double t, bool ccw, double la) {
    final decl = _sun(jd + t).$1;
    final v = (-_sin(angle) - _sin(decl) * _sin(la)) / (_cos(decl) * _cos(la));
    return midDay(t) + (_arccos(v) / 15) * (ccw ? -1 : 1);
  }

  double asrTime(double factor, double t) {
    final decl = _sun(jd + t).$1;
    return angleTime(-_arccot(factor + _tan((lat - decl).abs())), t, false, lat);
  }

  const riseSet = 0.833;
  final mg = m['maghrib'], ish = m['isha'];
  final fajrAngle = (m['fajr'] as num).toDouble();
  Map<String, double> raw(double la) => {
        'fajr': angleTime(fajrAngle, 5 / 24, true, la),
        'sunrise': angleTime(riseSet, 6 / 24, true, la),
        'dhuhr': midDay(12 / 24),
        'asr': asrTime(hanafi ? 2 : 1, 13 / 24),
        'sunset': angleTime(riseSet, 18 / 24, false, la),
        'maghrib': mg is num ? angleTime(mg.toDouble(), 18 / 24, false, la) : double.nan,
        'isha': ish is num ? angleTime(ish.toDouble(), 18 / 24, false, la) : double.nan,
      };
  var t = raw(lat);
  if (t['sunrise']!.isNaN || t['sunset']!.isNaN) {
    final c = raw((lat >= 0 ? 1 : -1) * 48.6);
    c['dhuhr'] = t['dhuhr']!;
    c['asr'] = t['asr']!.isNaN ? c['asr']! : t['asr']!;
    t = c;
  }
  final maghrib = mg is Map ? t['sunset']! + (mg['min'] as num) / 60 : (mg is num ? t['maghrib']! : t['sunset']!);
  var fajr = t['fajr']!;
  var isha = ish is Map ? maghrib + (ish['min'] as num) / 60 : t['isha']!;
  if (lat.abs() > 48) {
    final night = _fixHour(t['sunrise']! - t['sunset']!);
    double portion(double a) => highLat == 'middle' ? night / 2 : highLat == 'seventh' ? night / 7 : (a / 60) * night;
    final fl = portion(fajrAngle);
    if (fajr.isNaN || _fixHour(t['sunrise']! - fajr) > fl) fajr = t['sunrise']! - fl;
    if (ish is num) {
      final il = portion(ish.toDouble());
      if (isha.isNaN || _fixHour(isha - t['sunset']!) > il) isha = t['sunset']! + il;
    }
  }
  final shift = tzh - lng / 15;
  final out = {'fajr': fajr, 'sunrise': t['sunrise']!, 'dhuhr': t['dhuhr']!, 'asr': t['asr']!, 'maghrib': maghrib, 'isha': isha};
  return {for (final p in spec.prayers) p: out[p]! + shift};
}

/// UTC offset (hours) of an IANA zone at an instant.
double tzOffsetHours(String name, int atMs) {
  try {
    final loc = tz.getLocation(name);
    return (tz.TZDateTime.fromMillisecondsSinceEpoch(loc, atMs).timeZoneOffset.inMinutes) / 60;
  } catch (_) {
    return 0;
  }
}

(int, int, int) civilDate(int atMs, String tzName) {
  final d = DateTime.fromMillisecondsSinceEpoch(atMs + (tzOffsetHours(tzName, atMs) * 3600000).round(), isUtc: true);
  return (d.year, d.month, d.day);
}

class PrayerDay {
  PrayerDay(this.tz, this.at);
  final double tz;
  final Map<String, int?> at;
}

PrayerDay prayerDay(PrayerSpec spec, int y, int m, int d, double lat, double lng, String tzName, {String? method, bool hanafi = false}) {
  final noon = DateTime.utc(y, m, d, 12).millisecondsSinceEpoch;
  final tzh = tzOffsetHours(tzName, noon - (tzOffsetHours(tzName, noon) * 3600000).round());
  final hours = computeHours(spec, y, m, d, lat, lng, tzh, method: method, hanafi: hanafi);
  final base = DateTime.utc(y, m, d).millisecondsSinceEpoch;
  return PrayerDay(tzh, {for (final p in spec.prayers) p: hours[p]!.isNaN ? null : base + ((hours[p]! - tzh) * 3600).round() * 1000});
}

(String, int) nextPrayer(PrayerSpec spec, int nowMs, double lat, double lng, String tzName, {String? method, bool hanafi = false}) {
  final (y, m, d) = civilDate(nowMs, tzName);
  for (var k = 0; k < 3; k++) {
    final dt = DateTime.utc(y, m, d + k);
    final t = prayerDay(spec, dt.year, dt.month, dt.day, lat, lng, tzName, method: method, hanafi: hanafi);
    for (final p in spec.prayers) {
      final a = t.at[p];
      if (a != null && a > nowMs) return (p, a);
    }
  }
  return ('fajr', nowMs);
}

/// Qibla bearing (degrees from north) and distance to the Kaaba (km).
(double, double) qibla(double lat, double lng) {
  const kl = 21.422487, kg = 39.826206;
  final dl = (kg - lng) * _r;
  final y = math.sin(dl);
  final x = math.cos(lat * _r) * math.tan(kl * _r) - math.sin(lat * _r) * math.cos(dl);
  final a = math.pow(math.sin((kl - lat) * _r / 2), 2) + math.cos(lat * _r) * math.cos(kl * _r) * math.pow(math.sin(dl / 2), 2);
  return (((math.atan2(y, x) / _r) + 360) % 360, 12742 * math.asin(math.sqrt(a)));
}
