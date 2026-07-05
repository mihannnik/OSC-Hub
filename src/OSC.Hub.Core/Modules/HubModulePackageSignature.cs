using System.Buffers.Binary;
using System.Security.Cryptography;

namespace OSC.Hub.Core.Modules;

public static class HubModulePackageSignature
{
    public static ReadOnlySpan<byte> FooterMagic => "HUBS"u8;
    public const ushort FooterVersion = 1;
    public const int FooterHeaderSize = 12;
    public const int Rsa2048SignatureLength = 256;
    public const int FooterSize = FooterHeaderSize + Rsa2048SignatureLength;

    public static void SignFile(string packagePath, RSA privateKey)
    {
        var body = File.ReadAllBytes(packagePath);
        var signature = privateKey.SignData(body, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (signature.Length != Rsa2048SignatureLength)
            throw new InvalidOperationException($"Unexpected RSA signature length: {signature.Length}");

        using var stream = new FileStream(packagePath, FileMode.Append, FileAccess.Write, FileShare.None);
        WriteFooter(stream, signature);
    }

    public static bool IsSigned(string path) =>
        TryGetBodyLength(path, out _, out _);

    public static bool VerifyFile(string path, RSA publicKey)
    {
        if (!TryGetBodyLength(path, out var bodyLength, out var signature) || signature is null)
            return false;

        var body = new byte[bodyLength];
        using var stream = File.OpenRead(path);
        stream.ReadExactly(body);
        return publicKey.VerifyData(body, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }

    public static bool TryGetBodyLength(string path, out long bodyLength, out byte[]? signature)
    {
        signature = null;
        bodyLength = 0;

        var fileLength = new FileInfo(path).Length;
        if (fileLength < FooterSize)
            return false;

        bodyLength = fileLength - FooterSize;
        using var stream = File.OpenRead(path);
        stream.Seek(bodyLength, SeekOrigin.Begin);

        Span<byte> header = stackalloc byte[FooterHeaderSize];
        stream.ReadExactly(header);
        if (!header[..4].SequenceEqual(FooterMagic))
            return false;

        var version = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
        if (version != FooterVersion)
            return false;

        var signatureLength = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
        if (signatureLength != Rsa2048SignatureLength)
            return false;

        signature = new byte[signatureLength];
        stream.ReadExactly(signature);
        return true;
    }

    private static void WriteFooter(Stream stream, byte[] signature)
    {
        stream.Write(FooterMagic);
        Span<byte> versionBytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(versionBytes, FooterVersion);
        stream.Write(versionBytes);
        Span<byte> reserved = stackalloc byte[2];
        stream.Write(reserved);
        Span<byte> lengthBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lengthBytes, signature.Length);
        stream.Write(lengthBytes);
        stream.Write(signature);
    }
}
