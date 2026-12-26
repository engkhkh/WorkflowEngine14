import 'dart:convert';
import 'package:http/http.dart' as http;
import 'package:shared_preferences/shared_preferences.dart';

class Session {
  Session({required this.server, required this.token, required this.id, required this.username, required this.displayName, required this.role, required this.permissions, this.tenantName});
  String server, token, id, username, displayName, role;
  List<String> permissions;
  String? tenantName;

  Map<String, dynamic> toJson() => {'server': server, 'token': token, 'id': id, 'username': username, 'displayName': displayName, 'role': role, 'permissions': permissions, 'tenantName': tenantName};
  factory Session.fromJson(Map<String, dynamic> j) => Session(
        server: j['server'] as String, token: j['token'] as String, id: (j['id'] ?? '') as String, username: (j['username'] ?? '') as String,
        displayName: (j['displayName'] ?? '') as String, role: (j['role'] ?? '') as String,
        permissions: ((j['permissions'] ?? []) as List).map((e) => e.toString()).toList(), tenantName: j['tenantName'] as String?);
}

class ErpRec {
  ErpRec({required this.id, required this.module, required this.kind, this.code, this.company, this.status, this.ref, this.createdBy, required this.data});
  String id, module, kind;
  String? code, company, status, ref, createdBy;
  Map<String, dynamic> data;
  factory ErpRec.fromJson(Map<String, dynamic> j) => ErpRec(
        id: j['id'] as String, module: (j['module'] ?? '') as String, kind: (j['kind'] ?? '') as String, code: j['code'] as String?,
        company: j['company'] as String?, status: j['status'] as String?, ref: j['ref'] as String?, createdBy: j['createdBy'] as String?,
        data: (j['data'] is Map) ? Map<String, dynamic>.from(j['data'] as Map) : <String, dynamic>{});
}

class WfTask {
  WfTask({required this.id, required this.nodeName, required this.priority, required this.decisions});
  String id, nodeName, priority;
  List<String> decisions;
  factory WfTask.fromJson(Map<String, dynamic> j) => WfTask(
        id: j['id'] as String, nodeName: (j['nodeName'] ?? '') as String, priority: (j['priority'] ?? 'Normal') as String,
        decisions: ((j['availableDecisions'] ?? []) as List).map((e) => e.toString()).toList());
}

class WfHistory {
  WfHistory({required this.nodeName, required this.action, this.actor, this.comment, this.timestamp});
  String nodeName, action;
  String? actor, comment, timestamp;
  factory WfHistory.fromJson(Map<String, dynamic> j) => WfHistory(
        nodeName: (j['nodeName'] ?? '') as String, action: (j['action'] ?? '') as String, actor: j['actor'] as String?, comment: j['comment'] as String?, timestamp: j['timestamp'] as String?);
}

class WfInstance {
  WfInstance({required this.id, required this.definitionName, required this.status, required this.startedAt, required this.history});
  String id, definitionName, status, startedAt;
  List<WfHistory> history;
  factory WfInstance.fromJson(Map<String, dynamic> j) => WfInstance(
        id: j['id'] as String, definitionName: (j['definitionName'] ?? '') as String, status: (j['status'] ?? '') as String, startedAt: (j['startedAt'] ?? '') as String,
        history: ((j['history'] ?? []) as List).map((e) => WfHistory.fromJson(Map<String, dynamic>.from(e as Map))).toList());
}

class WfDefinition {
  WfDefinition({required this.id, required this.name, required this.description});
  String id, name, description;
  factory WfDefinition.fromJson(Map<String, dynamic> j) => WfDefinition(id: j['id'] as String, name: (j['name'] ?? '') as String, description: (j['description'] ?? '') as String);
}

class ApiException implements Exception {
  ApiException(this.message, {this.unauthorized = false});
  final String message;
  final bool unauthorized;
  @override
  String toString() => message;
}

class Api {
  Api._();
  static final Api I = Api._();
  static const _key = 'wfe_flutter_session';
  Session? session;
  void Function()? onUnauthorized;

  static String defaultServer = 'http://10.0.2.2:5000';
  bool can(String p) => session?.permissions.contains(p) ?? false;

  String _base(String server) {
    var s = server.trim().replaceAll(RegExp(r'/+$'), '');
    if (s.endsWith('/api')) s = s.substring(0, s.length - 4);
    return '$s/api';
  }

  Future<Session?> load() async {
    try {
      final p = await SharedPreferences.getInstance();
      final raw = p.getString(_key);
      session = raw == null ? null : Session.fromJson(jsonDecode(raw) as Map<String, dynamic>);
    } catch (_) {
      session = null;
    }
    return session;
  }

  Future<void> _save(Session? s) async {
    session = s;
    try {
      final p = await SharedPreferences.getInstance();
      if (s == null) {
        await p.remove(_key);
        for (final k in p.getKeys().where((k) => k.startsWith(_cachePrefix)).toList()) { await p.remove(k); }
      } else {
        await p.setString(_key, jsonEncode(s.toJson()));
      }
    } catch (_) {/* storage is optional */}
  }

  Future<void> signOut() => _save(null);

  Future<Session> login(String server, String user, String pass) async {
    final res = await http.post(Uri.parse('${_base(server)}/auth/login'), headers: {'Content-Type': 'application/json'}, body: jsonEncode({'username': user, 'password': pass}));
    if (res.statusCode != 200) throw ApiException('login');
    final j = jsonDecode(res.body) as Map<String, dynamic>;
    final s = Session(
        server: server.trim(), token: j['token'] as String, id: (j['id'] ?? '') as String, username: (j['username'] ?? '') as String,
        displayName: (j['displayName'] ?? '') as String, role: (j['role'] ?? '') as String,
        permissions: ((j['permissions'] ?? []) as List).map((e) => e.toString()).toList(), tenantName: j['tenantName'] as String?);
    await _save(s);
    return s;
  }

  Future<void> refreshMe() async {
    try {
      final j = await _call('GET', '/users/me') as Map<String, dynamic>;
      final s = session;
      if (s == null) return;
      s.permissions = ((j['effectivePermissions'] ?? s.permissions) as List).map((e) => e.toString()).toList();
      s.displayName = (j['displayName'] ?? s.displayName) as String;
      s.role = (j['role'] ?? s.role) as String;
      await _save(s);
    } catch (_) {/* keep cached privileges */}
  }

  // Offline reading: every successful GET is kept on the device, and when the network is unreachable the last copy is served instead (cleared on sign-out).
  static const _cachePrefix = 'oc:';
  /// True when the last read was answered from the offline copy.
  bool servedFromCache = false;

  Future<dynamic> _call(String method, String path, [Object? body]) async {
    final s = session;
    if (s == null) throw ApiException('not signed in', unauthorized: true);
    if (method != 'GET') return _send(method, path, body);
    final key = '$_cachePrefix${s.username}@${s.server}$path';
    try {
      final r = await _send(method, path, body);
      servedFromCache = false;
      try { (await SharedPreferences.getInstance()).setString(key, jsonEncode(r)); } catch (_) {}
      return r;
    } on ApiException {
      rethrow;
    } catch (_) {
      final cached = (await SharedPreferences.getInstance()).getString(key);
      if (cached == null) rethrow;
      servedFromCache = true;
      return jsonDecode(cached);
    }
  }

  Future<dynamic> _send(String method, String path, [Object? body]) async {
    final s = session!;
    final uri = Uri.parse('${_base(s.server)}$path');
    final headers = {'Content-Type': 'application/json', 'Authorization': 'Bearer ${s.token}'};
    final enc = body == null ? null : jsonEncode(body);
    late http.Response res;
    switch (method) {
      case 'POST':
        res = await http.post(uri, headers: headers, body: enc);
        break;
      case 'PUT':
        res = await http.put(uri, headers: headers, body: enc);
        break;
      case 'DELETE':
        res = await http.delete(uri, headers: headers);
        break;
      default:
        res = await http.get(uri, headers: headers);
    }
    if (res.statusCode == 401) {
      await signOut();
      onUnauthorized?.call();
      throw ApiException('401', unauthorized: true);
    }
    final text = utf8.decode(res.bodyBytes);
    if (res.statusCode < 200 || res.statusCode >= 300) {
      var msg = text;
      try {
        final j = jsonDecode(text);
        if (j is Map) msg = (j['message'] ?? j['error'] ?? j['title'] ?? text).toString();
      } catch (_) {}
      throw ApiException(msg.isEmpty ? '${res.statusCode}' : msg);
    }
    return text.isEmpty ? null : jsonDecode(text);
  }

  List<Map<String, dynamic>> _list(dynamic v) => (v as List? ?? []).map((e) => Map<String, dynamic>.from(e as Map)).toList();

  Future<void> bizAction(String module, String kind, String id, String op, Map<String, dynamic> body) => _call('POST', '/erp/$module/bizact/$kind/$id/$op', body);
  Future<List<WfTask>> tasks() async => _list(await _call('GET', '/tasks')).map(WfTask.fromJson).toList();
  Future<void> completeTask(String id, String decision, String comment) => _call('POST', '/tasks/$id/complete', {'decision': decision, 'formData': {}, 'comment': comment});
  Future<List<WfInstance>> instances() async => _list(await _call('GET', '/instances')).map(WfInstance.fromJson).toList();
  Future<WfInstance> instance(String id) async => WfInstance.fromJson(Map<String, dynamic>.from(await _call('GET', '/instances/$id') as Map));
  Future<void> cancelInstance(String id) => _call('POST', '/instances/$id/cancel', {});
  Future<List<WfDefinition>> definitions() async => _list(await _call('GET', '/definitions')).map(WfDefinition.fromJson).toList();
  Future<void> startInstance(String defId, Map<String, dynamic> data) => _call('POST', '/instances/start', {'definitionId': defId, 'initialData': data});

  // Finance, HR, point of sale and hospital have their own API roots; everything else is /erp/<module>. HR employees are a plain table, mapped to/from the record shape.
  static const _roots = {'fin': '/finance', 'hr': '/hr', 'pos': '/pos', 'hos': '/hospital'};
  String _rp(String m, String k) => (m == 'hr' && k == 'employee') ? '/hr/employees' : '${_roots[m] ?? '/erp/$m'}/records/$k';
  bool _emp(String m, String k) => m == 'hr' && k == 'employee';
  Map<String, dynamic> _empToRec(Map<String, dynamic> e) {
    const skip = {'id', 'empNo', 'status', 'tenantId', 'createdAt', 'updatedAt'};
    return {'id': e['id'], 'module': 'hr', 'kind': 'employee', 'code': e['empNo'], 'status': e['status'], 'data': {for (final x in e.entries) if (!skip.contains(x.key)) x.key: x.value}};
  }
  Map<String, dynamic> _empBody(Map<String, dynamic> b, [String? id]) => {...Map<String, dynamic>.from((b['data'] ?? {}) as Map), 'empNo': b['code'], 'status': b['status'], if (id != null) 'id': id};
  Future<List<ErpRec>> records(String module, String kind) async {
    if (module == 'adm') return _admRecords(kind);
    final raw = _list(await _call('GET', '${_rp(module, kind)}${_emp(module, kind) ? '' : '?take=500'}'));
    return raw.map((e) => ErpRec.fromJson(_emp(module, kind) ? _empToRec(e) : e)).toList();
  }
  Future<void> createRecord(String module, String kind, Map<String, dynamic> body) => module == 'adm' ? _admWrite('POST', kind, null, body) : _call('POST', _rp(module, kind), _emp(module, kind) ? _empBody(body) : body);
  Future<void> updateRecord(String module, String kind, String id, Map<String, dynamic> body) => module == 'adm' ? _admWrite('PUT', kind, id, body) : _call('PUT', '${_rp(module, kind)}/$id', _emp(module, kind) ? _empBody(body, id) : body);
  Future<void> deleteRecord(String module, String kind, String id) => module == 'adm' ? _call('DELETE', '${_admPath(kind)}/$id') : _call('DELETE', '${_rp(module, kind)}/$id');
  // Setup & administration (users, roles, companies, branches): the portal's Setup screens shown as record lists.
  static String _admPath(String kind) => const {'user': '/users/admin', 'role': '/admin/rbac/roles', 'company': '/org/companies', 'branch': '/org/branches'}[kind]!;
  Map<String, dynamic> _admRec(String kind, Map<String, dynamic> x) {
    if (kind == 'user') {
      final d = <String, dynamic>{for (final k in ['displayName', 'email', 'role']) if (x.containsKey(k)) k: x[k]};
      if (x['branches'] != null && (x['branches'] as List).isNotEmpty) d['branches'] = x['branches'];
      if (x['permissions'] != null) d['permissions'] = x['permissions'];
      d['newPassword'] = '';
      return {'id': x['id'], 'module': 'adm', 'kind': kind, 'code': x['username'], 'status': x['isActive'] == false ? 'Inactive' : 'Active', 'data': d};
    }
    if (kind == 'role') {
      return {'id': x['role'], 'module': 'adm', 'kind': kind, 'code': x['role'], 'status': x['isSystem'] == true ? 'System' : 'Custom', 'data': {'name': x['name'] ?? '', 'users': x['users'] ?? 0, 'permissions': x['permissions'] ?? []}};
    }
    return {'id': x['code'], 'module': 'adm', 'kind': kind, 'code': x['code'], 'status': 'Active', 'data': {for (final e in x.entries) if (e.key != 'code') e.key: e.value}};
  }
  Future<List<ErpRec>> _admRecords(String kind) async {
    List raw;
    if (kind == 'user') {
      raw = _list(await _call('GET', '/users/admin'));
    } else if (kind == 'role') {
      raw = ((await _call('GET', '/admin/rbac') as Map)['roles'] ?? []) as List;
    } else {
      raw = ((await _call('GET', '/org') as Map)[kind == 'company' ? 'companies' : 'branches'] ?? []) as List;
    }
    return raw.map((e) => ErpRec.fromJson(_admRec(kind, Map<String, dynamic>.from(e as Map)))).toList();
  }
  Future<void> _admWrite(String method, String kind, String? rid, Map<String, dynamic> body) async {
    final d = Map<String, dynamic>.from((body['data'] ?? {}) as Map);
    final code = body['code'] ?? rid;
    if (kind == 'user') {
      final req = <String, dynamic>{'displayName': d['displayName'] ?? '', 'email': d['email'] ?? '', 'role': d['role'] ?? 'employee', 'isActive': body['status'] != 'Inactive', 'permissions': d['permissions'], 'branches': d['branches']};
      if (method == 'POST') {
        req['username'] = code;
        req['password'] = d['password'] ?? d['newPassword'] ?? '';
        await _call('POST', '/users/admin', req);
      } else {
        await _call('PUT', '/users/admin/$rid', req);
        if ((d['newPassword'] ?? '').toString().isNotEmpty) await _call('POST', '/users/admin/$rid/reset-password', {'password': d['newPassword']});
      }
      return;
    }
    if (kind == 'role') {
      if (method == 'POST') {
        final req = <String, dynamic>{'role': code, 'name': d['name'], 'copyFrom': d['copyFrom']};
        if (d['permissions'] != null && (d['permissions'] as List).isNotEmpty) req['permissions'] = d['permissions'];
        await _call('POST', '/admin/rbac/roles', req);
      } else {
        await _call('PUT', '/admin/rbac/roles/$rid', {'name': d['name'], 'permissions': d['permissions'] ?? []});
      }
      return;
    }
    final req = {...d, 'code': code};
    await _call(method, method == 'POST' ? _admPath(kind) : '${_admPath(kind)}/$rid', req);
  }
  /// The shared ERP assistant (POST api/assistant/chat): answers from the live data this user may see.
  Future<ChatReply> chat(String message, String lang, List<Map<String, String>> history) async =>
      ChatReply.fromJson(Map<String, dynamic>.from(await _call('POST', '/assistant/chat', {'message': message, 'lang': lang, 'history': history}) as Map));
  // ---- calendar & meetings (api/calendar) and custom modules (api/custom): same endpoints and privileges as the portal
  Future<List<Map<String, dynamic>>> calEvents(DateTime from, DateTime to) async =>
      _list(await _call('GET', '/calendar/events?from=${Uri.encodeComponent(from.toUtc().toIso8601String())}&to=${Uri.encodeComponent(to.toUtc().toIso8601String())}'));
  Future<List<Map<String, dynamic>>> calTodos() async => _list(await _call('GET', '/calendar/todos'));
  Future<void> calCreate(Map<String, dynamic> body) => _call('POST', '/calendar/events', body);
  Future<void> calToggle(String id) => _call('POST', '/calendar/events/$id/done', {});
  Future<void> calRemove(String id) => _call('DELETE', '/calendar/events/$id');
  Future<List<Map<String, dynamic>>> cusModules() async => _list(await _call('GET', '/custom/modules'));
  Future<List<Map<String, dynamic>>> cusRecords(String key) async => _list(await _call('GET', '/custom/records/$key?q='));
  Future<void> cusAdd(String key, Map<String, dynamic> data) => _call('POST', '/custom/records/$key', {'data': data});
  Future<void> cusSave(String key, String id, Map<String, dynamic> data) => _call('PUT', '/custom/records/$key/$id', {'data': data});
  Future<void> cusRemove(String key, String id) => _call('DELETE', '/custom/records/$key/$id');
  Future<void> approvalAct(String id, String op, String note) => _call('POST', '/erp/gov/approvals/$id/$op', {'note': note});
}

class ChatAction {
  ChatAction(this.label, this.module, this.kind);
  final String label, module, kind;
}

class ChatReply {
  ChatReply(this.reply, this.actions, this.suggestions);
  final String reply;
  final List<ChatAction> actions;
  final List<String> suggestions;
  factory ChatReply.fromJson(Map<String, dynamic> j) => ChatReply(
        (j['reply'] ?? '').toString(),
        [for (final a in (j['actions'] as List? ?? [])) ChatAction('${a['label']}', '${a['module']}', '${a['kind']}')],
        [for (final s in (j['suggestions'] as List? ?? [])) '$s'],
      );
}
