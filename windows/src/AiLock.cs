using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MyApps;

/// <summary>
/// This PC's key for questions from the person's phones, and the lock on questions and answers: docs/ai.md, "The lock". The server only
/// ever has the public half. Whatever is wrong with a box is one and the same <see cref="Refusal"/>, "unreadable".
/// </summary>
sealed class AiKey(RSA rsa)
{
    const int Wrapped = 384, Iv = 16, Mac = 32;
    static string FilePath => Path.Combine(Places.Data, "ai-key.dat");
    readonly byte[] modulus = rsa.ExportParameters(false).Modulus;

    /// <summary>What a phone locks its questions with.</summary>
    public string Public => Convert.ToBase64String(modulus);
    /// <summary>Six groups of four digits: the phone shows the same ones when nobody is in between.</summary>
    public string Code
    {
        get
        {
            var head = Encoding.ASCII.GetBytes("myapps ai pc key 1\n"); var all = new byte[head.Length + modulus.Length]; head.CopyTo(all, 0); modulus.CopyTo(all, head.Length);
            using var sha = SHA256.Create(); var h = sha.ComputeHash(all); var groups = new string[6]; for (var n = 0; n < 6; n++) groups[n] = ((h[2 * n] * 256 + h[2 * n + 1]) % 10000).ToString("0000"); return string.Join(" ", groups);
        }
    }

    /// <summary>The key of this PC, made the first time. That takes a moment, so not on the window's thread.</summary>
    public static AiKey Get()
    {
        try
        {
            if (File.Exists(FilePath)) { var kept = new RSACng(); kept.FromXmlString(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser))); return new AiKey(kept); }
        }
        catch (Exception e) when (e is IOException or CryptographicException or UnauthorizedAccessException or FormatException or System.Security.XmlSyntaxException) { Log.Write("This PC's AI key is damaged, a new one is made: " + e.GetType().Name); } // the phones ask about the new one
        var made = new RSACng(3072);
        try
        {
            Directory.CreateDirectory(Places.Data); var part = FilePath + ".part"; File.WriteAllBytes(part, ProtectedData.Protect(Encoding.UTF8.GetBytes(made.ToXmlString(true)), null, DataProtectionScope.CurrentUser));
            if (File.Exists(FilePath)) File.Replace(part, FilePath, null); else File.Move(part, FilePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
        return new AiKey(made);
    }

    /// <summary>Opens a question. `k` locks its answer.</summary>
    public string Open(string id, string app, string pc, string box, out byte[] k)
    {
        try
        {
            var b = Convert.FromBase64String(box); const int head = 1 + Wrapped; Check(b, head);
            var wrapped = new byte[Wrapped]; Buffer.BlockCopy(b, 1, wrapped, 0, Wrapped); k = rsa.Decrypt(wrapped, RSAEncryptionPadding.OaepSHA256); if (k.Length != 32) throw new CryptographicException();
            return Unlock("question", k, id, app, pc, b, head);
        }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException) { throw new Refusal("unreadable", "The question can't be read."); }
    }

    /// <summary>The answer to the question that came with `k`.</summary>
    public static string Lock(byte[] k, string id, string app, string pc, string text)
    {
        var iv = new byte[Iv]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(iv);
        using var aes = Aes(k, "answer", iv); using var to = aes.CreateEncryptor(); var plain = Encoding.UTF8.GetBytes(text); var body = to.TransformFinalBlock(plain, 0, plain.Length);
        var b = new byte[1 + Iv + body.Length + Mac]; b[0] = 1; iv.CopyTo(b, 1); body.CopyTo(b, 1 + Iv); MacOf("answer", k, id, app, pc, b).CopyTo(b, b.Length - Mac); return Convert.ToBase64String(b);
    }
#if TEST
    internal static string OpenAnswer(byte[] k, string id, string app, string pc, string box) { var b = Convert.FromBase64String(box); Check(b, 1); return Unlock("answer", k, id, app, pc, b, 1); }
#endif

    static void Check(byte[] b, int head) { var body = b.Length - head - Iv - Mac; if (body < 16 || body % 16 != 0 || b[0] != 1) throw new CryptographicException(); }
    static string Unlock(string what, byte[] k, string id, string app, string pc, byte[] b, int head)
    {
        var mac = MacOf(what, k, id, app, pc, b); var wrong = 0; for (var i = 0; i < Mac; i++) wrong |= mac[i] ^ b[b.Length - Mac + i]; // always all of it, so the time tells nothing
        if (wrong != 0) throw new CryptographicException();
        var iv = new byte[Iv]; Buffer.BlockCopy(b, head, iv, 0, Iv); using var aes = Aes(k, what, iv); using var from = aes.CreateDecryptor(); return new UTF8Encoding(false, true).GetString(from.TransformFinalBlock(b, head + Iv, b.Length - head - Iv - Mac));
    }
    static byte[] MacOf(string what, byte[] k, string id, string app, string pc, byte[] b)
    {
        using var h = new HMACSHA256(Part(k, what + " mac")); var place = Encoding.UTF8.GetBytes($"myapps-ai 1\n{what}\n{id}\n{app}\n{pc}\n");
        h.TransformBlock(place, 0, place.Length, null, 0); h.TransformFinalBlock(b, 0, b.Length - Mac); return h.Hash;
    }
    static byte[] Part(byte[] k, string name) { using var h = new HMACSHA256(k); return h.ComputeHash(Encoding.ASCII.GetBytes(name)); }
    static Aes Aes(byte[] k, string what, byte[] iv) => new AesCryptoServiceProvider { KeySize = 256, Mode = CipherMode.CBC, Padding = PaddingMode.PKCS7, Key = Part(k, what + " encrypt"), IV = iv };
}
