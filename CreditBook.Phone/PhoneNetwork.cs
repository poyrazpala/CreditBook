using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace CreditBook.Phone;

public record PhoneAddress(string Ip, bool IsPrivate, bool IsTailscale);

public static class PhoneNetwork
{
    /// <summary>Returns null for addresses a phone cannot use (loopback, link-local, IPv6).</summary>
    public static PhoneAddress? Classify(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address)) return null;
        var b = address.GetAddressBytes();
        if (b[0] == 0 || (b[0] == 169 && b[1] == 254)) return null;
        var isPrivate = b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
        return new PhoneAddress(address.ToString(), isPrivate, b[0] == 100 && b[1] is >= 64 and <= 127);
    }

    /// <summary>Only this computer, private and link-local networks and Tailscale may connect.</summary>
    public static bool IsAllowedRemote(IPAddress? address)
    {
        if (address is null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return (b[0] == 169 && b[1] == 254) || Classify(address) is { IsPrivate: true } or { IsTailscale: true };
    }

    public static IReadOnlyList<PhoneAddress> Addresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => Classify(a.Address)).OfType<PhoneAddress>().Where(a => a.IsPrivate || a.IsTailscale).Distinct()
                .OrderBy(a => a.IsPrivate ? 0 : 1).ToList();
        }
        catch (NetworkInformationException) { return []; }
    }
}
