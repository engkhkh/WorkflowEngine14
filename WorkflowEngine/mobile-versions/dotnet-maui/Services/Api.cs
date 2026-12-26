using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WorkflowErp.Services;

public sealed class Api
{
    public static Api I { get; } = new();
    private Api() { }

    public static string DefaultServer => DeviceInfo.Platform == DevicePlatform.Android ? "http://10.0.2.2:5000" : "http://localhost:5000";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(40) };
    private const string Key = "wfe_maui_session";

    public Session? Session { get; private set; }
    public event Action? SignedOut;
    public bool Can(string p) => Session != null && Session.Permissions.Contains(p);

    public void Load()
    {
        try { var raw = Preferences.Default.Get(Key, ""); Session = string.IsNullOrEmpty(raw) ? null : JsonSerializer.Deserialize<Session>(raw, Json); }
        catch { Session = null; }
    }

    private void Save(Session? s)
    {
        Session = s;
        if (s == null) ClearOfflineCache();
        try { if (s == null) Preferences.Default.Remove(Key); else Preferences.Default.Set(Key, JsonSerializer.Serialize(s)); } catch { /* storage is optional */ }
    }

    public void SignOut() { Save(null); SignedOut?.Invoke(); }

    private static string BaseUrl(string server)
    {
        var s = server.Trim().TrimEnd('/');
        if (s.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        return s + "/api";
    }

    public async Task Login(string server, string user, string pass)
    {
        var res = await _http.PostAsync(BaseUrl(server) + "/auth/login",
            new StringContent(JsonSerializer.Serialize(new { username = user, password = pass }), Encoding.UTF8, "application/json"));
        if (!res.IsSuccessStatusCode) throw new ApiException("login");
        var j = JsonNode.Parse(await res.Content.ReadAsStringAsync())!.AsObject();
        var s = new Session
        {
            Server = server.Trim(), Token = j["token"]?.GetValue<string>() ?? "", Id = j["id"]?.ToString() ?? "", Username = j["username"]?.ToString() ?? "",
            DisplayName = j["displayName"]?.ToString() ?? "", Role = j["role"]?.ToString() ?? "", TenantName = j["tenantName"]?.ToString(),
            Permissions = (j["permissions"] as JsonArray)?.Select(x => x?.ToString() ?? "").ToList() ?? new()
        };
        Save(s);
    }

    public async Task RefreshMe()
    {
        try
        {
            var j = (await Call(HttpMethod.Get, "/users/me")) as JsonObject;
            if (j == null || Session == null) return;
            if (j["effectivePermissions"] is JsonArray a) Session.Permissions = a.Select(x => x?.ToString() ?? "").ToList();
            Session.DisplayName = j["displayName"]?.ToString() ?? Session.DisplayName;
            Session.Role = j["role"]?.ToString() ?? Session.Role;
            Save(Session);
        }
        catch { /* keep cached privileges */ }
    }

    // Offline reading: every successful GET is kept on the device, and when the network is unreachable the last copy is served instead (cleared on sign-out).
    private static string CacheDir => Path.Combine(FileSystem.AppDataDirectory, "offline");
    /// <summary>True when the last read was answered from the offline copy.</summary>
    public bool ServedFromCache { get; private set; }
    private static void ClearOfflineCache() { try { if (Directory.Exists(CacheDir)) Directory.Delete(CacheDir, true); } catch { /* storage is optional */ } }
    private string CacheFile(Session s, string path)
    {
        var h = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"{s.Username}@{s.Server}{path}")));
        return Path.Combine(CacheDir, h + ".json");
    }

    private async Task<JsonNode?> Call(HttpMethod method, string path, object? body = null)
    {
        var s = Session ?? throw new ApiException("not signed in");
        if (method != HttpMethod.Get) return await Send(method, path, body);
        var file = CacheFile(s, path);
        try
        {
            var r = await Send(method, path, body);
            ServedFromCache = false;
            try { Directory.CreateDirectory(CacheDir); await File.WriteAllTextAsync(file, r?.ToJsonString() ?? "null"); } catch { /* storage is optional */ }
            return r;
        }
        catch (ApiException) { throw; }
        catch (Exception) when (File.Exists(file))
        {
            ServedFromCache = true;
            return JsonNode.Parse(await File.ReadAllTextAsync(file));
        }
    }

    private async Task<JsonNode?> Send(HttpMethod method, string path, object? body)
    {
        var s = Session ?? throw new ApiException("not signed in");
        var req = new HttpRequestMessage(method, BaseUrl(s.Server) + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.Token);
        if (body != null) req.Content = new StringContent(body is JsonNode n ? n.ToJsonString() : JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        var res = await _http.SendAsync(req);
        if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized) { SignOut(); throw new ApiException("401"); }
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
        {
            var msg = text;
            try { var o = JsonNode.Parse(text) as JsonObject; msg = o?["message"]?.ToString() ?? o?["error"]?.ToString() ?? o?["title"]?.ToString() ?? text; } catch { /* plain text */ }
            throw new ApiException(string.IsNullOrEmpty(msg) ? ((int)res.StatusCode).ToString() : msg);
        }
        return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
    }

    private async Task<List<T>> List<T>(string path) => (await Call(HttpMethod.Get, path))?.Deserialize<List<T>>(Json) ?? new();

    public Task<List<WfTask>> Tasks() => List<WfTask>("/tasks");
    public Task BizAction(string module, string kind, string id, string op, JsonObject body) => Call(HttpMethod.Post, $"/erp/{module}/bizact/{kind}/{id}/{op}", body);
    public Task CompleteTask(string id, string decision, string comment) => Call(HttpMethod.Post, $"/tasks/{id}/complete", new { decision, formData = new { }, comment });
    public Task<List<WfInstance>> Instances() => List<WfInstance>("/instances");
    public async Task<WfInstance?> Instance(string id) => (await Call(HttpMethod.Get, $"/instances/{id}"))?.Deserialize<WfInstance>(Json);
    public Task CancelInstance(string id) => Call(HttpMethod.Post, $"/instances/{id}/cancel", new { });
    public Task<List<WfDefinition>> Definitions() => List<WfDefinition>("/definitions");
    public Task StartInstance(string defId, Dictionary<string, object> data) => Call(HttpMethod.Post, "/instances/start", new { definitionId = defId, initialData = data });

    // Setup & administration (users, roles, companies, branches): the portal's Setup screens shown as record lists.
    private static string AdmPath(string kind) => kind switch { "user" => "/users/admin", "role" => "/admin/rbac/roles", "company" => "/org/companies", _ => "/org/branches" };
    private static ErpRec AdmRec(string kind, JsonObject x)
    {
        var data = new JsonObject();
        if (kind == "user")
        {
            foreach (var k in new[] { "displayName", "email", "role" }) if (x.ContainsKey(k)) data[k] = x[k]?.DeepClone();
            if (x["branches"] is JsonArray b && b.Count > 0) data["branches"] = b.DeepClone();
            if (x["permissions"] != null) data["permissions"] = x["permissions"]!.DeepClone();
            data["newPassword"] = "";
            return new ErpRec { Id = x["id"]?.ToString() ?? "", Module = "adm", Kind = kind, Code = x["username"]?.ToString(), Status = x["isActive"]?.GetValue<bool>() == false ? "Inactive" : "Active", Data = data };
        }
        if (kind == "role")
        {
            data["name"] = x["name"]?.ToString() ?? ""; data["users"] = x["users"]?.DeepClone() ?? 0; data["permissions"] = x["permissions"]?.DeepClone() ?? new JsonArray();
            return new ErpRec { Id = x["role"]?.ToString() ?? "", Module = "adm", Kind = kind, Code = x["role"]?.ToString(), Status = x["isSystem"]?.GetValue<bool>() == true ? "System" : "Custom", Data = data };
        }
        foreach (var kv in x) if (kv.Key != "code") data[kv.Key] = kv.Value?.DeepClone();
        return new ErpRec { Id = x["code"]?.ToString() ?? "", Module = "adm", Kind = kind, Code = x["code"]?.ToString(), Status = "Active", Data = data };
    }
    private async Task<List<ErpRec>> AdmRecords(string kind)
    {
        JsonArray rows;
        if (kind == "user") rows = (await Call(HttpMethod.Get, "/users/admin")) as JsonArray ?? new JsonArray();
        else if (kind == "role") rows = (await Call(HttpMethod.Get, "/admin/rbac"))?["roles"] as JsonArray ?? new JsonArray();
        else rows = (await Call(HttpMethod.Get, "/org"))?[kind == "company" ? "companies" : "branches"] as JsonArray ?? new JsonArray();
        return rows.Select(r => AdmRec(kind, r!.AsObject())).ToList();
    }
    private async Task AdmWrite(HttpMethod method, string kind, string? rid, JsonObject body)
    {
        var d = body["data"] as JsonObject ?? new JsonObject();
        var code = body["code"]?.ToString() ?? rid;
        var post = method == HttpMethod.Post;
        if (kind == "user")
        {
            var req = new JsonObject { ["displayName"] = d["displayName"]?.ToString() ?? "", ["email"] = d["email"]?.ToString() ?? "", ["role"] = d["role"]?.ToString() ?? "employee", ["isActive"] = body["status"]?.ToString() != "Inactive", ["permissions"] = d["permissions"]?.DeepClone(), ["branches"] = d["branches"]?.DeepClone() };
            var pw = d["newPassword"]?.ToString();
            if (post) { req["username"] = code; req["password"] = d["password"]?.ToString() ?? pw ?? ""; await Call(HttpMethod.Post, "/users/admin", req); }
            else { await Call(HttpMethod.Put, $"/users/admin/{rid}", req); if (!string.IsNullOrEmpty(pw)) await Call(HttpMethod.Post, $"/users/admin/{rid}/reset-password", new JsonObject { ["password"] = pw }); }
            return;
        }
        if (kind == "role")
        {
            if (post)
            {
                var req = new JsonObject { ["role"] = code, ["name"] = d["name"]?.ToString(), ["copyFrom"] = d["copyFrom"]?.ToString() };
                if (d["permissions"] is JsonArray pa && pa.Count > 0) req["permissions"] = pa.DeepClone();
                await Call(HttpMethod.Post, "/admin/rbac/roles", req);
            }
            else await Call(HttpMethod.Put, $"/admin/rbac/roles/{rid}", new JsonObject { ["name"] = d["name"]?.ToString(), ["permissions"] = d["permissions"]?.DeepClone() ?? new JsonArray() });
            return;
        }
        var o = (JsonObject)JsonNode.Parse(d.ToJsonString())!; o["code"] = code;
        await Call(method, post ? AdmPath(kind) : $"{AdmPath(kind)}/{rid}", o);
    }
    // Finance, HR, point of sale and hospital have their own API roots; everything else is /erp/<module>. HR employees are a plain table, mapped to/from the record shape.
    private static readonly Dictionary<string, string> Roots = new() { ["fin"] = "/finance", ["hr"] = "/hr", ["pos"] = "/pos", ["hos"] = "/hospital" };
    private static bool IsEmp(string m, string k) => m == "hr" && k == "employee";
    private static string Rp(string m, string k) => IsEmp(m, k) ? "/hr/employees" : $"{(Roots.TryGetValue(m, out var r) ? r : "/erp/" + m)}/records/{k}";
    private static JsonObject EmpBody(JsonObject b, string? id = null)
    {
        var o = b["data"] is JsonObject d ? (JsonObject)JsonNode.Parse(d.ToJsonString())! : new JsonObject();
        o["empNo"] = b["code"]?.DeepClone(); o["status"] = b["status"]?.DeepClone();
        if (id != null) o["id"] = id;
        return o;
    }
    public async Task<List<ErpRec>> Records(string module, string kind)
    {
        if (module == "adm") return await AdmRecords(kind);
        if (!IsEmp(module, kind)) return await List<ErpRec>($"{Rp(module, kind)}?take=500");
        var skip = new HashSet<string> { "id", "empNo", "status", "tenantId", "createdAt", "updatedAt" };
        var rows = (await Call(HttpMethod.Get, Rp(module, kind))) as JsonArray ?? new JsonArray();
        return rows.Select(x => x!.AsObject()).Select(e =>
        {
            var data = new JsonObject();
            foreach (var kv in e) if (!skip.Contains(kv.Key)) data[kv.Key] = kv.Value?.DeepClone();
            return new ErpRec { Id = e["id"]?.ToString() ?? "", Module = "hr", Kind = "employee", Code = e["empNo"]?.ToString(), Status = e["status"]?.ToString(), Data = data };
        }).ToList();
    }
    public Task CreateRecord(string module, string kind, JsonObject body) => module == "adm" ? AdmWrite(HttpMethod.Post, kind, null, body) : Call(HttpMethod.Post, Rp(module, kind), IsEmp(module, kind) ? EmpBody(body) : body);
    public Task UpdateRecord(string module, string kind, string id, JsonObject body) => module == "adm" ? AdmWrite(HttpMethod.Put, kind, id, body) : Call(HttpMethod.Put, $"{Rp(module, kind)}/{id}", IsEmp(module, kind) ? EmpBody(body, id) : body);
    public Task DeleteRecord(string module, string kind, string id) => module == "adm" ? Call(HttpMethod.Delete, $"{AdmPath(kind)}/{id}") : Call(HttpMethod.Delete, $"{Rp(module, kind)}/{id}");
    /// <summary>The shared ERP assistant (POST api/assistant/chat): answers from the live data this user may see.</summary>
    public async Task<ChatReply> Chat(string message, string lang, List<ChatTurn> history)
        => (await Call(HttpMethod.Post, "/assistant/chat", new { message, lang, history }))?.Deserialize<ChatReply>(Json) ?? new ChatReply();
    // ---- calendar & meetings (api/calendar) and custom modules (api/custom): same endpoints and privileges as the portal
    private async Task<List<JsonObject>> Objs(string path) => ((await Call(HttpMethod.Get, path)) as JsonArray)?.Select(x => x!.AsObject()).ToList() ?? new();
    public Task<List<JsonObject>> CalEvents(DateTime from, DateTime to) => Objs($"/calendar/events?from={Uri.EscapeDataString(from.ToUniversalTime().ToString("o"))}&to={Uri.EscapeDataString(to.ToUniversalTime().ToString("o"))}");
    public Task<List<JsonObject>> CalTodos() => Objs("/calendar/todos");
    public Task CalCreate(JsonObject body) => Call(HttpMethod.Post, "/calendar/events", body);
    public Task CalToggle(string id) => Call(HttpMethod.Post, $"/calendar/events/{id}/done", new { });
    public Task CalRemove(string id) => Call(HttpMethod.Delete, $"/calendar/events/{id}");
    public Task<List<JsonObject>> CusModules() => Objs("/custom/modules");
    public Task<List<JsonObject>> CusRecords(string key) => Objs($"/custom/records/{key}?q=");
    public Task CusAdd(string key, JsonObject data) => Call(HttpMethod.Post, $"/custom/records/{key}", new JsonObject { ["data"] = data });
    public Task CusSave(string key, string id, JsonObject data) => Call(HttpMethod.Put, $"/custom/records/{key}/{id}", new JsonObject { ["data"] = data });
    public Task CusRemove(string key, string id) => Call(HttpMethod.Delete, $"/custom/records/{key}/{id}");
    public Task ApprovalAct(string id, string op, string note) => Call(HttpMethod.Post, $"/erp/gov/approvals/{id}/{op}", new { note });
}
