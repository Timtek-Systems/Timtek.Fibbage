using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using QRCoder;

namespace Timtek.Fibbage.Web;

/// <summary>Finds the game URL to share with other players on the local network.</summary>
public static class LanJoinLink
{
    /// <summary>Creates a PNG data URL for a QR code that encodes the LAN join URL.</summary>
    public static string CreateQrImageUrl(string joinUrl)
    {
        using var qrData = QRCodeGenerator.GenerateQrCode(joinUrl, QRCodeGenerator.ECCLevel.M);
        using var qrCode = new PngByteQRCode(qrData);
        var image = qrCode.GetGraphic(8);
        var base64 = Convert.ToBase64String(image);
        return $"data:image/png;base64,{base64}";
    }

    internal static IEnumerable<(IPAddress Address, bool HasGateway)> GetNetworkAddresses()
    {
        return from adapter in NetworkInterface.GetAllNetworkInterfaces()
               where adapter.OperationalStatus == OperationalStatus.Up
                   && adapter.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
               let properties = adapter.GetIPProperties()
               let hasGateway = properties.GatewayAddresses.Any(gateway =>
                   gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any))
               from unicast in properties.UnicastAddresses
               where unicast.Address.AddressFamily == AddressFamily.InterNetwork
               select (unicast.Address, hasGateway);
    }

    /// <summary>Returns a LAN join URL, or null when no suitable listener and address are available.</summary>
    public static string? GetUrl(IEnumerable<string> listeners, IEnumerable<(IPAddress Address, bool HasGateway)> networkAddresses, IPAddress? localAddress)
    {
        if (localAddress?.IsIPv4MappedToIPv6 == true)
        {
            localAddress = localAddress.MapToIPv4();
        }

        var httpListeners = listeners
            .Where(address => Uri.IsWellFormedUriString(address, UriKind.Absolute))
            .Select(address => new Uri(address))
            .Where(address => address.Scheme == Uri.UriSchemeHttp && !address.IsLoopback)
            .ToArray();

        if (httpListeners.Length == 0)
        {
            return null;
        }

        var candidates = (from network in networkAddresses
                          let connectedHere = network.Address.Equals(localAddress)
                          let listener = httpListeners.FirstOrDefault(address => ListensOn(address, network.Address))
                          where listener is not null
                          orderby connectedHere descending, network.HasGateway descending
                          select (network.Address, Preferred: connectedHere || network.HasGateway, Listener: listener))
            .DistinctBy(candidate => candidate.Address)
            .Take(2)
            .ToArray();

        if (candidates.Length == 0 || (candidates.Length > 1 && !candidates[0].Preferred))
        {
            return null;
        }

        var selected = candidates[0];
        var url = new UriBuilder(selected.Listener) { Host = selected.Address.ToString() };
        return url.Uri.AbsoluteUri;
    }

    private static bool ListensOn(Uri listener, IPAddress address) =>
        listener.IdnHost is "0.0.0.0" or "::" || listener.IdnHost == address.ToString();
}
