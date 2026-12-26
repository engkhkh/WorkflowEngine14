import AsyncStorage from '@react-native-async-storage/async-storage';

export interface Session {
  server: string; token: string; id: string; username: string; displayName: string; role: string;
  permissions: string[]; tenantName?: string;
}
export interface ErpRec {
  id: string; module: string; kind: string; code?: string | null; company?: string | null; branch?: string | null;
  status?: string | null; ref?: string | null; parent?: string | null; data: Record<string, any>; createdBy?: string | null; createdAt?: string;
}
export interface WfTask { id: string; instanceId: string; nodeName: string; priority?: string; availableDecisions: string[]; createdAt: string; }
export interface WfInstance { id: string; definitionName: string; status: string; startedAt: string; data: Record<string, any>; history: { timestamp: string; nodeName: string; action: string; actor?: string; comment?: string }[]; }
export interface WfDefinition { id: string; name: string; description: string; }

const KEY = 'wfe_rn_session';
let session: Session | null = null;

export const defaultServer = 'http://10.0.2.2:5000';
export const getSession = () => session;
export async function loadSession(): Promise<Session | null> {
  try { const raw = await AsyncStorage.getItem(KEY); session = raw ? (JSON.parse(raw) as Session) : null; } catch { session = null; }
  return session;
}
async function saveSession(s: Session | null) {
  session = s;
  try { if (s) await AsyncStorage.setItem(KEY, JSON.stringify(s)); else await AsyncStorage.removeItem(KEY); } catch { /* storage is optional */ }
}
export const can = (p: string) => !!session && session.permissions.includes(p);
export const signOut = async () => { await saveSession(null); try { const ks = (await AsyncStorage.getAllKeys()).filter(k => k.startsWith('oc:')); if (ks.length) await AsyncStorage.multiRemove(ks); } catch { /* storage is optional */ } };

function base(server: string) { return server.replace(/\/+$/, '').replace(/\/api$/, '') + '/api'; }

// Offline reading: every successful GET is kept on the device, and when the network is unreachable the last copy is served instead (cleared on sign-out).
const CACHE = 'oc:';
let servedFromCache = false;
/** True when the last read was answered from the offline copy. */
export const isOffline = () => servedFromCache;
async function call<T>(method: string, path: string, body?: unknown): Promise<T> {
  if (!session) throw new Error('not signed in');
  if (method !== 'GET') return send<T>(method, path, body);
  const key = `${CACHE}${session.username}@${session.server}${path}`;
  try {
    const r = await send<T>(method, path, body);
    servedFromCache = false;
    AsyncStorage.setItem(key, JSON.stringify(r ?? null)).catch(() => {});
    return r;
  } catch (e: any) {
    if (e instanceof ApiError) throw e;
    const cached = await AsyncStorage.getItem(key);
    if (cached == null) throw e;
    servedFromCache = true;
    return JSON.parse(cached) as T;
  }
}

class ApiError extends Error {}

async function send<T>(method: string, path: string, body?: unknown): Promise<T> {
  if (!session) throw new Error('not signed in');
  const res = await fetch(base(session.server) + path, {
    method,
    headers: { 'Content-Type': 'application/json', Authorization: 'Bearer ' + session.token },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (res.status === 401) { await signOut(); throw new ApiError('401'); }
  const text = await res.text();
  if (!res.ok) {
    let msg = text;
    try { const j = JSON.parse(text); msg = j.message ?? j.error ?? j.title ?? text; } catch { /* plain text */ }
    throw new ApiError(msg || String(res.status));
  }
  return (text ? JSON.parse(text) : undefined) as T;
}

export async function login(server: string, username: string, password: string): Promise<Session> {
  const res = await fetch(base(server) + '/auth/login', {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ username, password }),
  });
  if (!res.ok) throw new Error('login');
  const j = await res.json();
  const s: Session = {
    server, token: j.token, id: j.id, username: j.username, displayName: j.displayName, role: j.role,
    permissions: j.permissions ?? [], tenantName: j.tenantName,
  };
  await saveSession(s);
  return s;
}

/** Re-reads the privileges (an admin may have changed them since sign-in). */
export async function refreshMe() {
  try {
    const me = await call<{ effectivePermissions: string[]; displayName: string; role: string }>('GET', '/users/me');
    if (session) await saveSession({ ...session, permissions: me.effectivePermissions ?? session.permissions, displayName: me.displayName, role: me.role });
  } catch { /* keep the cached privileges */ }
}

export const bizAction = (module: string, kind: string, id: string, op: string, body: unknown) => call('POST', `/erp/${module}/bizact/${kind}/${id}/${op}`, body);
export const tasks = () => call<WfTask[]>('GET', '/tasks');
export const completeTask = (id: string, decision: string, comment: string) => call('POST', `/tasks/${id}/complete`, { decision, formData: {}, comment });
export const instances = () => call<WfInstance[]>('GET', '/instances');
export const instance = (id: string) => call<WfInstance>('GET', `/instances/${id}`);
export const cancelInstance = (id: string) => call('POST', `/instances/${id}/cancel`, {});
export const definitions = () => call<WfDefinition[]>('GET', '/definitions');
export const startInstance = (definitionId: string, initialData: Record<string, any>) => call<WfInstance>('POST', '/instances/start', { definitionId, initialData });

// Setup & administration (users, roles, companies, branches): the portal's Setup screens shown as record lists.
const ADM: Record<string, string> = { user: '/users/admin', role: '/admin/rbac/roles', company: '/org/companies', branch: '/org/branches' };
const admRec = (kind: string, x: any): ErpRec => {
  if (kind === 'user') {
    const data: Record<string, any> = {};
    ['displayName', 'email', 'role'].forEach(k => { if (k in x) data[k] = x[k]; });
    if (x.branches?.length) data.branches = x.branches;
    if (x.permissions != null) data.permissions = x.permissions;
    data.newPassword = '';
    return { id: x.id, module: 'adm', kind, code: x.username, status: x.isActive === false ? 'Inactive' : 'Active', data };
  }
  if (kind === 'role') return { id: x.role, module: 'adm', kind, code: x.role, status: x.isSystem ? 'System' : 'Custom', data: { name: x.name ?? '', users: x.users ?? 0, permissions: x.permissions ?? [] } };
  const { code, ...data } = x;
  return { id: code, module: 'adm', kind, code, status: 'Active', data };
};
const admRecords = async (kind: string): Promise<ErpRec[]> => {
  if (kind === 'user') return (await call<any[]>('GET', '/users/admin')).map(x => admRec(kind, x));
  if (kind === 'role') return ((await call<any>('GET', '/admin/rbac')).roles ?? []).map((x: any) => admRec(kind, x));
  const snap = await call<any>('GET', '/org');
  return (snap[kind === 'company' ? 'companies' : 'branches'] ?? []).map((x: any) => admRec(kind, x));
};
const admWrite = async (method: 'POST' | 'PUT', kind: string, rid: string | undefined, r: Partial<ErpRec>): Promise<ErpRec> => {
  const d = r.data ?? {}; const code = r.code ?? rid;
  if (kind === 'user') {
    const req: any = { displayName: d.displayName ?? '', email: d.email ?? '', role: d.role ?? 'employee', isActive: r.status !== 'Inactive', permissions: d.permissions, branches: d.branches };
    if (method === 'POST') await call('POST', '/users/admin', { ...req, username: code, password: d.password ?? d.newPassword ?? '' });
    else { await call('PUT', `/users/admin/${rid}`, req); if (d.newPassword) await call('POST', `/users/admin/${rid}/reset-password`, { password: d.newPassword }); }
  } else if (kind === 'role') {
    if (method === 'POST') await call('POST', '/admin/rbac/roles', { role: code, name: d.name, copyFrom: d.copyFrom, ...(d.permissions?.length ? { permissions: d.permissions } : {}) });
    else await call('PUT', `/admin/rbac/roles/${rid}`, { name: d.name, permissions: d.permissions ?? [] });
  } else await call(method, method === 'POST' ? ADM[kind] : `${ADM[kind]}/${rid}`, { ...d, code });
  return { id: rid ?? String(code), module: 'adm', kind, data: d } as ErpRec;
};
// Finance, HR, point of sale and hospital have their own API roots; everything else is /erp/<module>. HR employees are a plain table, mapped to/from the record shape.
const ROOTS: Record<string, string> = { fin: '/finance', hr: '/hr', pos: '/pos', hos: '/hospital' };
const isEmp = (m: string, k: string) => m === 'hr' && k === 'employee';
const rp = (m: string, k: string) => (isEmp(m, k) ? '/hr/employees' : `${ROOTS[m] ?? `/erp/${m}`}/records/${k}`);
const empToRec = (e: any): ErpRec => { const { id, empNo, status, tenantId, createdAt, updatedAt, ...data } = e; return { id, module: 'hr', kind: 'employee', code: empNo, status, data } as ErpRec; };
const empBody = (r: Partial<ErpRec>, id?: string) => ({ ...(r.data ?? {}), empNo: r.code, status: r.status, ...(id ? { id } : {}) });
export const records = async (module: string, kind: string) => {
  if (module === 'adm') return admRecords(kind);
  const rows = await call<any[]>('GET', isEmp(module, kind) ? rp(module, kind) : `${rp(module, kind)}?take=500`);
  return (isEmp(module, kind) ? rows.map(empToRec) : rows) as ErpRec[];
};
export const createRecord = (module: string, kind: string, r: Partial<ErpRec>) => module === 'adm' ? admWrite('POST', kind, undefined, r) : call<ErpRec>('POST', rp(module, kind), isEmp(module, kind) ? empBody(r) : r);
export const updateRecord = (module: string, kind: string, id: string, r: Partial<ErpRec>) => module === 'adm' ? admWrite('PUT', kind, id, r) : call<ErpRec>('PUT', `${rp(module, kind)}/${id}`, isEmp(module, kind) ? empBody(r, id) : r);
export const deleteRecord = (module: string, kind: string, id: string) => module === 'adm' ? call<void>('DELETE', `${ADM[kind]}/${id}`) : call<void>('DELETE', `${rp(module, kind)}/${id}`);
export const approvalAct = (id: string, op: 'approve' | 'reject', note: string) => call('POST', `/erp/gov/approvals/${id}/${op}`, { note });

export interface ChatAction { label: string; module: string; kind: string; id?: string | null; }
export interface ChatReply { reply: string; actions: ChatAction[]; suggestions: string[]; source?: string; }
/** The shared ERP assistant (POST api/assistant/chat): answers from the live data this user may see. */
export const chat = (message: string, lang: string, history: { from: string; text: string }[]) =>
  call<ChatReply>('POST', '/assistant/chat', { message, lang, history });

// ---- calendar & meetings (api/calendar) and custom modules (api/custom): same endpoints and privileges as the portal
export interface CalItem { id: string; kind: 'event' | 'meeting' | 'todo'; title: string; start: string | null; end: string | null; status?: string | null; data: { notes?: string; location?: string; allDay?: boolean } }
export const calEvents = (from: Date, to: Date) => call<CalItem[]>('GET', `/calendar/events?from=${encodeURIComponent(from.toISOString())}&to=${encodeURIComponent(to.toISOString())}`);
export const calTodos = () => call<CalItem[]>('GET', '/calendar/todos');
export const calCreate = (i: { kind: 'event' | 'todo'; title: string; start?: string | null; end?: string | null; notes?: string; location?: string }) => call<any>('POST', '/calendar/events', i);
export const calToggle = (id: string) => call<CalItem>('POST', `/calendar/events/${id}/done`, {});
export const calRemove = (id: string) => call<void>('DELETE', `/calendar/events/${id}`);

export interface CusField { key: string; label: string; labelAr?: string | null; type: 'text' | 'textarea' | 'number' | 'date' | 'select' | 'checkbox' | 'email' | 'phone'; required?: boolean; options?: string[] }
export interface CusModule { key: string; def: { title: string; titleAr?: string | null; icon: string; color: string; fields: CusField[] } }
export interface CusRecord { id: string; code: string; status?: string; data: Record<string, any> }
export const cusModules = () => call<CusModule[]>('GET', '/custom/modules');
export const cusRecords = (key: string) => call<CusRecord[]>('GET', `/custom/records/${key}?q=`);
export const cusAdd = (key: string, data: Record<string, any>) => call<CusRecord>('POST', `/custom/records/${key}`, { data });
export const cusSave = (key: string, id: string, data: Record<string, any>) => call<CusRecord>('PUT', `/custom/records/${key}/${id}`, { data });
export const cusRemove = (key: string, id: string) => call<void>('DELETE', `/custom/records/${key}/${id}`);
