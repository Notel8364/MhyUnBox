using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace MhyunBox.Services;

public static class NexusConfigService
{
	public sealed class Account
	{
		public string User = "";

		public string Host = "";

		public int Port = 25565;

		public string Group = "默认";

		public int Proxy = -1;

		public string Note = "";

		public bool AutoReconnect;

		public bool LastOnline;

		public string Key => User + "@" + Host + ":" + Port;

		public string Display
		{
			get
			{
				StringBuilder sb = new StringBuilder();
				sb.Append(User).Append(" @ ").Append(Host)
					.Append(':')
					.Append(Port);
				sb.Append("｜分组：").Append(string.IsNullOrWhiteSpace(Group) ? "默认" : Group);
				sb.Append((Proxy >= 0) ? ("｜代理 #" + (Proxy + 1)) : "｜直连");
				sb.Append(AutoReconnect ? "｜自动重连" : "｜不自动重连");
				if (LastOnline)
				{
					sb.Append("｜上次在线");
				}
				if (!string.IsNullOrWhiteSpace(Note))
				{
					sb.Append("｜").Append(Note);
				}
				return sb.ToString();
			}
		}
	}

	public sealed class Proxy
	{
		public string Type = "socks5";

		public string Host = "";

		public int Port = 1080;

		public string User = "";

		public string Pass = "";

		public string Display => Type + "://" + Host + ":" + Port + (string.IsNullOrWhiteSpace(User) ? "" : "（带认证）");
	}

	public sealed class Snapshot
	{
		public bool Exists;

		public List<Account> Accounts = new List<Account>();

		public List<Proxy> Proxies = new List<Proxy>();

		public bool AdaptiveTick = true;

		public int MaxCpuPct = 40;

		public int MinBandPct = 20;

		public int TickRatePathing = 100;

		public int TickRateIdle = 20;

		public int RejoinMinMs = 3000;

		public int RejoinMaxMs = 8000;

		public int ConnectDelayMs = 500;

		public float[] PriorityCurve = new float[6] { 100f, 60f, 35f, 20f, 12f, 8f };

		public string CardMode = "WATERFALL";

		public string CardSort = "DEFAULT";

		public string CardDensity = "NORMAL";

		public string LiveViewSize = "320x180";

		public bool HdFont = true;

		public string ViewAccount = "";
	}

	private static readonly JsonSerializerOptions WriteOptions = new JsonSerializerOptions
	{
		WriteIndented = true,
		TypeInfoResolver = new DefaultJsonTypeInfoResolver()
	};

	public static string ConfigPath(string gameDir)
	{
		return Path.Combine(gameDir ?? "", "config", "mythosnexus.json");
	}

	public static Snapshot Load(string gameDir)
	{
		Snapshot snapshot = new Snapshot();
		string path = ConfigPath(gameDir);
		if (string.IsNullOrWhiteSpace(gameDir) || !File.Exists(path))
		{
			return snapshot;
		}
		try
		{
			JsonObject root = ParseRoot(File.ReadAllText(path));
			snapshot.Exists = true;
			if (root["proxies"] is JsonArray proxies)
			{
				foreach (JsonNode node in proxies)
				{
					if (node is JsonObject p)
					{
						snapshot.Proxies.Add(new Proxy
						{
							Type = Str(p, "type", "socks5"),
							Host = Str(p, "host"),
							Port = Int(p, "port", 1080),
							User = Str(p, "user"),
							Pass = Str(p, "pass")
						});
					}
				}
			}
			HashSet<string> lastOnline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (root["lastOnline"] is JsonArray online)
			{
				foreach (JsonNode node2 in online)
				{
					if (node2 is JsonValue v && v.TryGetValue<string>(out string s) && !string.IsNullOrWhiteSpace(s))
					{
						lastOnline.Add(s);
					}
				}
			}
			if (root["accounts"] is JsonArray accounts)
			{
				foreach (JsonNode node3 in accounts)
				{
					if (node3 is JsonObject a)
					{
						string user = Str(a, "username");
						string host = Str(a, "host");
						if (!string.IsNullOrWhiteSpace(user) && !string.IsNullOrWhiteSpace(host) && !string.Equals(host.Trim(), "null", StringComparison.OrdinalIgnoreCase))
						{
							Account account = new Account
							{
								User = user,
								Host = host,
								Port = Int(a, "port", 25565)
							};
							account.LastOnline = lastOnline.Contains(account.Key);
							snapshot.Accounts.Add(account);
						}
					}
				}
			}
			if (root["bindings"] is JsonObject bindings)
			{
				foreach (Account account2 in snapshot.Accounts)
				{
					string key = FindProperty(bindings, account2.Key);
					if (key != null && bindings[key] is JsonObject b)
					{
						account2.Group = Str(b, "group", "默认");
						account2.Proxy = Int(b, "proxy", -1);
						account2.Note = Str(b, "note");
						account2.AutoReconnect = Bool(b, "autoReconnect", fallback: false);
					}
				}
			}
			snapshot.AdaptiveTick = Bool(root, "adaptiveTick", fallback: true);
			snapshot.MaxCpuPct = Int(root, "maxCpuPct", 40);
			snapshot.MinBandPct = Int(root, "minBandPct", 20);
			snapshot.TickRatePathing = Int(root, "tickRatePathing", 100);
			snapshot.TickRateIdle = Int(root, "tickRateIdle", 20);
			snapshot.RejoinMinMs = Int(root, "rejoinMinMs", 3000);
			snapshot.RejoinMaxMs = Int(root, "rejoinMaxMs", 8000);
			snapshot.ConnectDelayMs = Int(root, "connectDelayMs", 500);
			snapshot.CardMode = Str(root, "cardMode", "WATERFALL");
			snapshot.CardSort = Str(root, "cardSort", "DEFAULT");
			snapshot.CardDensity = Str(root, "cardDensity", "NORMAL");
			snapshot.LiveViewSize = Str(root, "liveViewSize", "320x180");
			snapshot.HdFont = Bool(root, "hdFont", fallback: true);
			snapshot.ViewAccount = Str(root, "viewAccount");
			if (root["priorityCurve"] is JsonArray { Count: >=6 } curve)
			{
				List<float> values = new List<float>();
				foreach (JsonNode node4 in curve)
				{
					if (node4 is JsonValue v2 && v2.TryGetValue<float>(out var f))
					{
						values.Add(f);
					}
				}
				if (values.Count >= 6)
				{
					snapshot.PriorityCurve = values.Take(6).ToArray();
				}
			}
		}
		catch
		{
		}
		return snapshot;
	}

	public static int PruneOrphanMarkerBindings(string gameDir, IReadOnlySet<int>? allowedPorts, bool clearAllLoopback = false)
	{
		if (string.IsNullOrWhiteSpace(gameDir) || !File.Exists(ConfigPath(gameDir)))
		{
			return 0;
		}
		try
		{
			JsonObject root = LoadRoot(gameDir, out var existed);
			if (!existed)
			{
				return 0;
			}
			HashSet<string> accountKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (root["accounts"] is JsonArray accounts)
			{
				foreach (JsonNode node in accounts)
				{
					if (node is JsonObject a)
					{
						accountKeys.Add(KeyOf(a));
					}
				}
			}
			int removed = 0;
			if (root["bindings"] is JsonObject bindings)
			{
				bool clearAll = clearAllLoopback;
				foreach (KeyValuePair<string, JsonNode> kv in bindings.ToList())
				{
					if (!(kv.Value is JsonObject b) || (!clearAll && !string.Equals(Str(b, "note"), "MhyunBox 机器人号代理", StringComparison.Ordinal)))
					{
						continue;
					}
					string key = kv.Key;
					int at = key.IndexOf('@');
					int colon = key.LastIndexOf(':');
					if (at > 0 && colon > at && int.TryParse(key.Substring(colon + 1), out var port))
					{
						string host = key.Substring(at + 1, colon - at - 1);
						if ((string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) && (clearAll || allowedPorts == null || !allowedPorts.Contains(port)) && !accountKeys.Contains(key))
						{
							bindings.Remove(key);
							removed++;
						}
					}
				}
			}
			if (removed > 0)
			{
				SaveRoot(gameDir, root);
			}
			return removed;
		}
		catch
		{
			return 0;
		}
	}

	public static void WriteBotAccount(string gameDir, string user, int port, string group, string note)
	{
		string u = (user ?? "").Trim();
		if (string.IsNullOrWhiteSpace(gameDir) || u.Length == 0 || port <= 0)
		{
			return;
		}
		string g = (string.IsNullOrWhiteSpace(group) ? "默认" : group.Trim());
		port = Math.Max(1, Math.Min(65535, port));
		JsonObject root = LoadRoot(gameDir, out var _);
		string loopHost = "127.0.0.1";
		string key = u + "@" + loopHost + ":" + port;
		if (root["accounts"] is JsonArray accounts)
		{
			for (int i = accounts.Count - 1; i >= 0; i--)
			{
				if (accounts[i] is JsonObject a)
				{
					string host = Str(a, "host");
					if ((string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) && Int(a, "port", 25565) != port && string.Equals(Str(a, "username"), u, StringComparison.OrdinalIgnoreCase))
					{
						accounts.RemoveAt(i);
					}
				}
			}
		}
		if (root["bindings"] is JsonObject oldBindings)
		{
			List<string> stale = new List<string>();
			foreach (KeyValuePair<string, JsonNode> item in oldBindings)
			{
				string k = item.Key;
				int at = k.IndexOf('@');
				int colon = k.LastIndexOf(':');
				if (at > 0 && colon > at && int.TryParse(k.Substring(colon + 1), out var p) && p != port)
				{
					string who = k.Substring(0, at);
					string h = k.Substring(at + 1, colon - at - 1);
					if ((string.Equals(h, "127.0.0.1", StringComparison.OrdinalIgnoreCase) || string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase)) && string.Equals(who, u, StringComparison.OrdinalIgnoreCase))
					{
						stale.Add(k);
					}
				}
			}
			foreach (string k2 in stale)
			{
				oldBindings.Remove(k2);
			}
		}
		if (root["lastOnline"] is JsonArray online)
		{
			for (int i2 = online.Count - 1; i2 >= 0; i2--)
			{
				if (online[i2] is JsonValue v && v.TryGetValue<string>(out string s) && s.StartsWith(u + "@", StringComparison.OrdinalIgnoreCase))
				{
					int colon2 = s.LastIndexOf(':');
					if (colon2 > 0 && int.TryParse(s.Substring(colon2 + 1), out var p2) && p2 != port && (s.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) > 0 || s.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) > 0))
					{
						online.RemoveAt(i2);
					}
				}
			}
		}
		JsonArray accountList = EnsureArray(root, "accounts");
		if (!accountList.OfType<JsonObject>().Any((JsonObject obj) => string.Equals(Str(obj, "username"), u, StringComparison.OrdinalIgnoreCase) && string.Equals(Str(obj, "host"), loopHost, StringComparison.OrdinalIgnoreCase) && Int(obj, "port", 25565) == port))
		{
			accountList.Add(new JsonObject
			{
				["username"] = u,
				["host"] = loopHost,
				["port"] = port
			});
		}
		JsonObject bindings = EnsureObject(root, "bindings");
		string existingKey = FindProperty(bindings, key);
		JsonObject binding = new JsonObject();
		if (existingKey != null && bindings[existingKey] is JsonObject old)
		{
			foreach (KeyValuePair<string, JsonNode> kv in old.ToList())
			{
				binding[kv.Key] = kv.Value?.DeepClone();
			}
			bindings.Remove(existingKey);
		}
		binding["group"] = g;
		binding["proxy"] = -1;
		binding["note"] = note ?? "";
		binding["autoReconnect"] = true;
		bindings[key] = binding;
		JsonArray marks = EnsureArray(root, "lastOnline");
		if (!marks.Any((JsonNode n) => n is JsonValue jsonValue && jsonValue.TryGetValue<string>(out string value) && string.Equals(value, key, StringComparison.OrdinalIgnoreCase)))
		{
			marks.Add(key);
		}
		SaveRoot(gameDir, root);
	}

	public static void SaveAccount(string gameDir, string user, string host, int port, string group, int proxy, bool autoReconnect, string note)
	{
		string u = (user ?? "").Trim();
		string h = (host ?? "").Trim();
		string g = (string.IsNullOrWhiteSpace(group) ? "默认" : group.Trim());
		if (u.Length == 0 || h.Length == 0)
		{
			throw new ArgumentException("账号名与服务器地址不能为空");
		}
		port = Math.Max(1, Math.Min(65535, port));
		JsonObject root = LoadRoot(gameDir, out var _);
		JsonArray accounts = EnsureArray(root, "accounts");
		if (!accounts.OfType<JsonObject>().Any((JsonObject a) => string.Equals(Str(a, "username"), u, StringComparison.OrdinalIgnoreCase) && string.Equals(Str(a, "host"), h, StringComparison.OrdinalIgnoreCase) && Int(a, "port", 25565) == port))
		{
			accounts.Add(new JsonObject
			{
				["username"] = u,
				["host"] = h,
				["port"] = port
			});
		}
		string key = u + "@" + h + ":" + port;
		JsonObject bindings = EnsureObject(root, "bindings");
		string existingKey = FindProperty(bindings, key);
		JsonObject binding = new JsonObject();
		if (existingKey != null && bindings[existingKey] is JsonObject old)
		{
			foreach (KeyValuePair<string, JsonNode> kv in old.ToList())
			{
				binding[kv.Key] = kv.Value?.DeepClone();
			}
			bindings.Remove(existingKey);
		}
		binding["group"] = g;
		binding["proxy"] = Math.Max(-1, proxy);
		binding["note"] = note ?? "";
		binding["autoReconnect"] = autoReconnect;
		bindings[key] = binding;
		SaveRoot(gameDir, root);
	}

	public static bool SetLocalAutoJoinZone(string gameDir, string userName, int port, int zone)
	{
		string name = (userName ?? "").Trim();
		if (string.IsNullOrWhiteSpace(gameDir) || name.Length == 0 || port <= 0)
		{
			return false;
		}
		int value = Math.Max(0, Math.Min(88, zone));
		JsonObject root = LoadRoot(gameDir, out var _);
		bool changed = false;
		if (root["accounts"] is JsonArray accounts)
		{
			foreach (JsonNode node in accounts)
			{
				if (!(node is JsonObject a) || !string.Equals(Str(a, "username"), name, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				string host = Str(a, "host");
				if (string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
				{
					string key = FindProperty(a, "autoJoinZone") ?? "autoJoinZone";
					if (Int(a, "autoJoinZone", int.MinValue) != value)
					{
						a[key] = value;
						changed = true;
					}
				}
			}
		}
		if (root["bindings"] is JsonObject bindings)
		{
			foreach (KeyValuePair<string, JsonNode> kv in bindings.ToList())
			{
				if (!(kv.Value is JsonObject b))
				{
					continue;
				}
				int at = kv.Key.IndexOf('@');
				int colon = kv.Key.LastIndexOf(':');
				if (at <= 0 || colon <= at || !string.Equals(kv.Key.Substring(0, at), name, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				string host2 = kv.Key.Substring(at + 1, colon - at - 1);
				if (string.Equals(host2, "127.0.0.1", StringComparison.OrdinalIgnoreCase) || string.Equals(host2, "localhost", StringComparison.OrdinalIgnoreCase))
				{
					string field = FindProperty(b, "autoJoinZone") ?? "autoJoinZone";
					if (Int(b, "autoJoinZone", int.MinValue) != value)
					{
						b[field] = value;
						changed = true;
					}
				}
			}
		}
		if (changed)
		{
			SaveRoot(gameDir, root);
		}
		return changed;
	}

	public static void RemoveAccount(string gameDir, string key)
	{
		if (string.IsNullOrWhiteSpace(key))
		{
			return;
		}
		JsonObject root = LoadRoot(gameDir, out var _);
		if (root["accounts"] is JsonArray accounts)
		{
			for (int i = accounts.Count - 1; i >= 0; i--)
			{
				if (accounts[i] is JsonObject a && string.Equals(KeyOf(a), key, StringComparison.OrdinalIgnoreCase))
				{
					accounts.RemoveAt(i);
				}
			}
		}
		if (root["bindings"] is JsonObject bindings)
		{
			string existingKey = FindProperty(bindings, key);
			if (existingKey != null)
			{
				bindings.Remove(existingKey);
			}
		}
		if (root["lastOnline"] is JsonArray online)
		{
			for (int i2 = online.Count - 1; i2 >= 0; i2--)
			{
				if (online[i2] is JsonValue v && v.TryGetValue<string>(out string s) && string.Equals(s, key, StringComparison.OrdinalIgnoreCase))
				{
					online.RemoveAt(i2);
				}
			}
		}
		if (root["syncGroups"] is JsonArray groups)
		{
			foreach (JsonNode node in groups)
			{
				if (!(node is JsonObject grp) || !(grp["members"] is JsonArray members))
				{
					continue;
				}
				for (int i3 = members.Count - 1; i3 >= 0; i3--)
				{
					if (members[i3] is JsonValue v2 && v2.TryGetValue<string>(out string s2) && string.Equals(s2, key, StringComparison.OrdinalIgnoreCase))
					{
						members.RemoveAt(i3);
					}
				}
			}
		}
		SaveRoot(gameDir, root);
	}

	public static bool UpdateLocalAccountPort(string gameDir, string user, int newPort, IReadOnlySet<int>? protectedPorts)
	{
		string name = (user ?? "").Trim();
		if (string.IsNullOrWhiteSpace(gameDir) || name.Length == 0 || newPort <= 0)
		{
			return false;
		}
		JsonObject root = LoadRoot(gameDir, out var _);
		bool changed = false;
		if (root["accounts"] is JsonArray accounts)
		{
			foreach (JsonNode node in accounts)
			{
				if (node is JsonObject a && string.Equals(Str(a, "username"), name, StringComparison.OrdinalIgnoreCase))
				{
					string host = Str(a, "host");
					bool loopback = string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
					int port = Int(a, "port", 25565);
					if (loopback && port != newPort && (protectedPorts == null || !protectedPorts.Contains(port)))
					{
						a["port"] = newPort;
						changed = true;
					}
				}
			}
		}
		if (root["bindings"] is JsonObject bindings)
		{
			List<(string, string, JsonNode)> moves = new List<(string, string, JsonNode)>();
			foreach (KeyValuePair<string, JsonNode> kv in bindings)
			{
				string key = kv.Key;
				int at = key.IndexOf('@');
				int colon = key.LastIndexOf(':');
				if (at > 0 && colon > at && int.TryParse(key.Substring(colon + 1), out var port2) && port2 != newPort && string.Equals(key.Substring(0, at), name, StringComparison.OrdinalIgnoreCase))
				{
					string host2 = key.Substring(at + 1, colon - at - 1);
					if ((string.Equals(host2, "127.0.0.1", StringComparison.OrdinalIgnoreCase) || string.Equals(host2, "localhost", StringComparison.OrdinalIgnoreCase)) && (protectedPorts == null || !protectedPorts.Contains(port2)))
					{
						moves.Add((key, key.Substring(0, at + 1) + host2 + ":" + newPort, kv.Value));
					}
				}
			}
			foreach (var (oldKey, newKey, value) in moves)
			{
				bindings.Remove(oldKey);
				if (!bindings.ContainsKey(newKey))
				{
					bindings[newKey] = value?.DeepClone();
				}
				changed = true;
			}
		}
		if (root["lastOnline"] is JsonArray online)
		{
			for (int i = 0; i < online.Count; i++)
			{
				if (online[i] is JsonValue v && v.TryGetValue<string>(out string s) && s.StartsWith(name + "@", StringComparison.OrdinalIgnoreCase))
				{
					int colon2 = s.LastIndexOf(':');
					if (colon2 > 0 && int.TryParse(s.Substring(colon2 + 1), out var port3) && port3 != newPort && (s.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) > 0 || s.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) > 0) && (protectedPorts == null || !protectedPorts.Contains(port3)))
					{
						online[i] = s.Substring(0, colon2 + 1) + newPort;
						changed = true;
					}
				}
			}
		}
		if (changed)
		{
			SaveRoot(gameDir, root);
		}
		return changed;
	}

	public static void SaveViewAccount(string gameDir, string account)
	{
		if (!string.IsNullOrWhiteSpace(gameDir))
		{
			JsonObject root = LoadRoot(gameDir, out var _);
			root["viewAccount"] = (account ?? "").Trim();
			SaveRoot(gameDir, root);
		}
	}

	private static JsonObject LoadRoot(string gameDir, out bool existed)
	{
		string path = ConfigPath(gameDir);
		existed = false;
		if (string.IsNullOrWhiteSpace(gameDir) || !File.Exists(path))
		{
			return new JsonObject();
		}
		try
		{
			existed = true;
			return ParseRoot(File.ReadAllText(path));
		}
		catch
		{
			return new JsonObject();
		}
	}

	private static JsonObject ParseRoot(string text)
	{
		JsonNode node = JsonNode.Parse(text);
		return (node as JsonObject) ?? new JsonObject();
	}

	private static void SaveRoot(string gameDir, JsonObject root)
	{
		string path = ConfigPath(gameDir);
		string dir = Path.GetDirectoryName(path) ?? "";
		Directory.CreateDirectory(dir);
		string json = root.ToJsonString(WriteOptions);
		string tmp = path + ".tmp";
		File.WriteAllText(tmp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		File.Move(tmp, path, overwrite: true);
	}

	private static JsonArray EnsureArray(JsonObject root, string key)
	{
		if (root[key] is JsonArray array)
		{
			return array;
		}
		return (JsonArray)(root[key] = new JsonArray());
	}

	private static JsonObject EnsureObject(JsonObject root, string key)
	{
		if (root[key] is JsonObject obj)
		{
			return obj;
		}
		return (JsonObject)(root[key] = new JsonObject());
	}

	private static string? FindProperty(JsonObject obj, string key)
	{
		foreach (KeyValuePair<string, JsonNode> kv in obj)
		{
			if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
			{
				return kv.Key;
			}
		}
		return null;
	}

	private static string KeyOf(JsonObject account)
	{
		return Str(account, "username") + "@" + Str(account, "host") + ":" + Int(account, "port", 25565);
	}

	private static string Str(JsonObject obj, string key, string fallback = "")
	{
		try
		{
			if (obj[key] is JsonValue v && v.TryGetValue<string>(out string s))
			{
				return s ?? fallback;
			}
		}
		catch
		{
		}
		return fallback;
	}

	private static int Int(JsonObject obj, string key, int fallback)
	{
		try
		{
			if (obj[key] is JsonValue v)
			{
				if (v.TryGetValue<int>(out var i))
				{
					return i;
				}
				if (v.TryGetValue<double>(out var d))
				{
					return (int)d;
				}
				if (v.TryGetValue<string>(out string s) && int.TryParse(s, out var parsed))
				{
					return parsed;
				}
			}
		}
		catch
		{
		}
		return fallback;
	}

	private static bool Bool(JsonObject obj, string key, bool fallback)
	{
		try
		{
			if (obj[key] is JsonValue v && v.TryGetValue<bool>(out var b))
			{
				return b;
			}
		}
		catch
		{
		}
		return fallback;
	}
}
