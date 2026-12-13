using System;
using System.Security.Cryptography;
using System.Text;

namespace MhyunBox.Services;

public static class Fernet
{
	private const byte VersionByte = 128;

	public static byte[] Base64UrlDecode(string text)
	{
		string s = text.Replace('-', '+').Replace('_', '/');
		s = s.TrimEnd('=');
		int pad = (4 - s.Length % 4) % 4;
		s = s.PadRight(s.Length + pad, '=');
		return Convert.FromBase64String(s);
	}

	public static string Base64UrlEncode(byte[] data)
	{
		return Convert.ToBase64String(data).Replace('+', '-').Replace('/', '_');
	}

	public static byte[] DeriveKey(string seed)
	{
		return SHA256.HashData(Encoding.UTF8.GetBytes(seed));
	}

	public static bool TryDecrypt(byte[] key, string token, out byte[]? plaintext)
	{
		plaintext = null;
		if (key == null || key.Length != 32 || string.IsNullOrWhiteSpace(token))
		{
			return false;
		}
		byte[] data;
		try
		{
			data = Base64UrlDecode(token.Trim());
		}
		catch (FormatException)
		{
			return false;
		}
		if (data.Length < 73)
		{
			return false;
		}
		if (data[0] != 128)
		{
			return false;
		}
		ReadOnlySpan<byte> span = data.AsSpan();
		ReadOnlySpan<byte> signed = span.Slice(0, data.Length - 32);
		ReadOnlySpan<byte> hmac = span.Slice(data.Length - 32);
		byte[] expected;
		using (HMACSHA256 h = new HMACSHA256(key.AsSpan(0, 16).ToArray()))
		{
			expected = h.ComputeHash(signed.ToArray());
		}
		if (!CryptographicOperations.FixedTimeEquals(expected.AsSpan(), hmac))
		{
			return false;
		}
		byte[] iv = span.Slice(9, 16).ToArray();
		byte[] ciphertext = span.Slice(25, data.Length - 25 - 32).ToArray();
		try
		{
			using Aes aes = Aes.Create();
			aes.Key = key.AsSpan(16, 16).ToArray();
			aes.IV = iv;
			aes.Mode = CipherMode.CBC;
			aes.Padding = PaddingMode.PKCS7;
			using ICryptoTransform decryptor = aes.CreateDecryptor();
			plaintext = decryptor.TransformFinalBlock(ciphertext, 0, ciphertext.Length);
			return true;
		}
		catch (CryptographicException)
		{
			plaintext = null;
			return false;
		}
	}

	public static string Encrypt(byte[] key, byte[] plaintext, long unixTimestamp = 0L)
	{
		if (key == null || key.Length != 32)
		{
			throw new ArgumentException("Fernet key must be 32 bytes", "key");
		}
		byte[] iv = RandomNumberGenerator.GetBytes(16);
		byte[] cipher;
		using (Aes aes = Aes.Create())
		{
			aes.Key = key.AsSpan(16, 16).ToArray();
			aes.IV = iv;
			aes.Mode = CipherMode.CBC;
			aes.Padding = PaddingMode.PKCS7;
			using ICryptoTransform enc = aes.CreateEncryptor();
			cipher = enc.TransformFinalBlock(plaintext, 0, plaintext.Length);
		}
		byte[] ts = BitConverter.GetBytes(unixTimestamp);
		if (BitConverter.IsLittleEndian)
		{
			Array.Reverse(ts);
		}
		byte[] body = new byte[25 + cipher.Length];
		body[0] = 128;
		Array.Copy(ts, 0, body, 1, 8);
		Array.Copy(iv, 0, body, 9, 16);
		Array.Copy(cipher, 0, body, 25, cipher.Length);
		byte[] sig;
		using (HMACSHA256 h = new HMACSHA256(key.AsSpan(0, 16).ToArray()))
		{
			sig = h.ComputeHash(body);
		}
		byte[] tokenBytes = new byte[body.Length + 32];
		Array.Copy(body, 0, tokenBytes, 0, body.Length);
		Array.Copy(sig, 0, tokenBytes, body.Length, 32);
		return Base64UrlEncode(tokenBytes);
	}
}
