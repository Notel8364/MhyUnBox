using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MhyunBox.Services;

internal static class CredentialProtector
{
	private const string Prefix = "ENC1:";

	private static readonly byte[] Key = SHA256.HashData(Encoding.UTF8.GetBytes("MhyunBox::" + Environment.MachineName + "::" + Environment.UserName + "::cred-v1"));

	public static string Encrypt(string plain)
	{
		if (string.IsNullOrEmpty(plain))
		{
			return "";
		}
		try
		{
			using Aes aes = Aes.Create();
			aes.Key = Key;
			aes.GenerateIV();
			using MemoryStream ms = new MemoryStream();
			ms.Write(aes.IV);
			using (CryptoStream cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
			{
				byte[] data = Encoding.UTF8.GetBytes(plain);
				cs.Write(data, 0, data.Length);
			}
			return "ENC1:" + Convert.ToBase64String(ms.ToArray());
		}
		catch
		{
			return "";
		}
	}

	public static string Decrypt(string stored)
	{
		if (string.IsNullOrEmpty(stored))
		{
			return "";
		}
		if (!stored.StartsWith("ENC1:", StringComparison.Ordinal))
		{
			return stored;
		}
		try
		{
			byte[] data = Convert.FromBase64String(stored.Substring("ENC1:".Length));
			if (data.Length <= 16)
			{
				return "";
			}
			using Aes aes = Aes.Create();
			aes.Key = Key;
			aes.IV = data.AsSpan(0, 16).ToArray();
			using MemoryStream ms = new MemoryStream(data, 16, data.Length - 16);
			using CryptoStream cs = new CryptoStream(ms, aes.CreateDecryptor(), CryptoStreamMode.Read);
			using StreamReader reader = new StreamReader(cs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			return reader.ReadToEnd();
		}
		catch
		{
			return "";
		}
	}
}
