using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MhyunBox.Services;

public static class AppLock
{
	private const string VaultPrefix = "ENC2:";

	private const string DataKeyName = "datakey_v2";

	private const string LegacyRecordName = "applock_record";

	private const string LegacyMachineKeyName = "applock_machinekey";

	private static byte[]? _dataKey;

	private static List<byte[]> _keys = new List<byte[]>();

	private static readonly object Sync = new object();

	private static byte[] EnsureDataKey()
	{
		if (_dataKey != null)
		{
			return _dataKey;
		}
		lock (Sync)
		{
			if (_dataKey != null)
			{
				return _dataKey;
			}
			List<byte[]> keys = new List<byte[]>();
			byte[] legacy = TryRecoverLegacyDataKey();
			if (legacy != null)
			{
				keys.Add(legacy);
			}
			try
			{
				string b64 = SecureStore.Load("datakey_v2");
				if (!string.IsNullOrWhiteSpace(b64))
				{
					if (b64.TrimStart().StartsWith("[", StringComparison.Ordinal))
					{
						using JsonDocument doc = JsonDocument.Parse(b64);
						foreach (JsonElement item in doc.RootElement.EnumerateArray())
						{
							if (item.ValueKind != JsonValueKind.String)
							{
								continue;
							}
							string kb = item.GetString();
							if (kb == null || kb.Length <= 0)
							{
								continue;
							}
							try
							{
								byte[] key = Convert.FromBase64String(kb);
								if (key.Length == 32 && !keys.Any((byte[] k) => k.SequenceEqual(key)))
								{
									keys.Add(key);
								}
							}
							catch
							{
							}
						}
					}
					else
					{
						byte[] key2 = Convert.FromBase64String(b64);
						if (key2.Length == 32 && !keys.Any((byte[] k) => k.SequenceEqual(key2)))
						{
							keys.Add(key2);
						}
					}
				}
			}
			catch
			{
			}
			if (keys.Count == 0)
			{
				byte[] generated = RandomNumberGenerator.GetBytes(32);
				keys.Add(generated);
				LogHelper.Log("[数据密钥] 已生成本机数据密钥（Cookie/Token 加密落盘用，跨启动复用）");
			}
			try
			{
				SecureStore.Save("datakey_v2", JsonSerializer.Serialize(keys.Select((byte[] k) => Convert.ToBase64String(k)).ToList()));
				if (legacy != null)
				{
					LogHelper.Log("[数据密钥] 已从旧程序锁记录恢复原数据密钥为主密钥（旧账号会话全部可用" + ((keys.Count > 1) ? "；无锁版本期间的密钥保留做解密回退）" : "）"));
				}
			}
			catch (Exception ex)
			{
				LogHelper.LogError(ex, "[数据密钥] 持久化失败（密钥仅本次会话内有效）");
			}
			_keys = keys;
			_dataKey = keys[0];
			return _dataKey;
		}
	}

	private static byte[]? TryRecoverLegacyDataKey()
	{
		try
		{
			string recordJson = SecureStore.Load("applock_record");
			if (string.IsNullOrWhiteSpace(recordJson))
			{
				return null;
			}
			using JsonDocument doc = JsonDocument.Parse(recordJson);
			if (!doc.RootElement.TryGetProperty("AutoWrapped", out var aw) || aw.ValueKind != JsonValueKind.String)
			{
				return null;
			}
			string autoWrapped = aw.GetString();
			if (string.IsNullOrEmpty(autoWrapped))
			{
				return null;
			}
			string machineKeyB64 = SecureStore.Load("applock_machinekey");
			if (string.IsNullOrWhiteSpace(machineKeyB64))
			{
				return null;
			}
			byte[] machineKey = Convert.FromBase64String(machineKeyB64);
			byte[] dataKey = AesDecrypt(machineKey, Convert.FromBase64String(autoWrapped));
			return (dataKey.Length == 32) ? dataKey : null;
		}
		catch
		{
			return null;
		}
	}

	public static string VaultEncrypt(string plain)
	{
		if (string.IsNullOrEmpty(plain))
		{
			return "";
		}
		try
		{
			return "ENC2:" + Convert.ToBase64String(AesEncrypt(EnsureDataKey(), Encoding.UTF8.GetBytes(plain)));
		}
		catch
		{
			return plain;
		}
	}

	public static string VaultDecrypt(string stored)
	{
		if (string.IsNullOrEmpty(stored))
		{
			return "";
		}
		if (!stored.StartsWith("ENC2:", StringComparison.Ordinal))
		{
			return stored;
		}
		EnsureDataKey();
		byte[] data;
		try
		{
			data = Convert.FromBase64String(stored.Substring("ENC2:".Length));
		}
		catch
		{
			return "";
		}
		foreach (byte[] key in _keys)
		{
			try
			{
				byte[] plain = AesDecrypt(key, data);
				return Encoding.UTF8.GetString(plain);
			}
			catch
			{
			}
		}
		return "";
	}

	private static byte[] AesEncrypt(byte[] key, byte[] plain)
	{
		using Aes aes = Aes.Create();
		aes.Key = key;
		aes.GenerateIV();
		using MemoryStream ms = new MemoryStream();
		ms.Write(aes.IV);
		using (CryptoStream cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
		{
			cs.Write(plain, 0, plain.Length);
		}
		return ms.ToArray();
	}

	private static byte[] AesDecrypt(byte[] key, byte[] data)
	{
		if (data.Length <= 16)
		{
			throw new InvalidDataException("密文长度不合法");
		}
		using Aes aes = Aes.Create();
		aes.Key = key;
		aes.IV = data.AsSpan(0, 16).ToArray();
		using MemoryStream ms = new MemoryStream(data, 16, data.Length - 16);
		using CryptoStream cs = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Read);
		using MemoryStream output = new MemoryStream();
		cs.CopyTo(output);
		return output.ToArray();
	}
}
