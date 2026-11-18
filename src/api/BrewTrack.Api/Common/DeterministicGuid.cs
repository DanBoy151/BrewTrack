using System.Security.Cryptography;
using System.Text;

namespace BrewTrack.Api.Common;

/// <summary>
/// A name-based (version 5) UUID. Used where an audit row needs a uuid for something keyed by text,
/// such as a setting key, because audit_log.entity_id is a uuid.
/// </summary>
public static class DeterministicGuid
{
    private static readonly Guid DnsNamespace = new("6ba7b810-9dad-11d1-80b4-00c04fd430c8"); // RFC 4122 DNS namespace

    public static Guid From(string name)
    {
        var ns = DnsNamespace.ToByteArray();
        SwapByteOrder(ns);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var input = new byte[ns.Length + nameBytes.Length];
        ns.CopyTo(input, 0);
        nameBytes.CopyTo(input, ns.Length);
        var hash = SHA1.HashData(input);
        var bytes = new byte[16];
        Array.Copy(hash, bytes, 16);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        SwapByteOrder(bytes);
        return new Guid(bytes);
    }

    private static void SwapByteOrder(byte[] guid)
    {
        (guid[0], guid[3]) = (guid[3], guid[0]);
        (guid[1], guid[2]) = (guid[2], guid[1]);
        (guid[4], guid[5]) = (guid[5], guid[4]);
        (guid[6], guid[7]) = (guid[7], guid[6]);
    }
}
