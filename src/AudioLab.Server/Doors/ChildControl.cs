using System.Net;
using System.Security.Cryptography;
using System.Text;
using AudioLab.Server.Configuration;
using Microsoft.Extensions.Primitives;

namespace AudioLab.Server.Doors;

/// <summary>Authenticates the extension on the child control channel only. It cannot identify a user.</summary>
internal sealed class ChildControl
{
    private readonly byte[] _secret;

    internal ChildControl(AudioLabOptions options)
    {
        if (options.Door.Kind != DoorKind.Swarm || options.Child.Secret is not { Length: >= DoorOptions.MinSecretLength } secret
            || secret == options.Door.ProxySecret)
        {
            throw new InvalidOperationException("The child control channel requires a separate launch secret.");
        }
        _secret = Encoding.UTF8.GetBytes(secret);
    }

    internal bool Allows(HttpContext context)
    {
        IHeaderDictionary headers = context.Request.Headers;
        if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) || headers.ContainsKey("Origin"))
        {
            return false;
        }
        if (headers.TryGetValue("Sec-Fetch-Site", out StringValues site) && (site.Count != 1 || site[0] != "none"))
        {
            return false;
        }
        return headers.TryGetValue(ChildOptions.SecretHeader, out StringValues values) && values.Count == 1
            && values[0] is { } supplied && CryptographicOperations.FixedTimeEquals(_secret, Encoding.UTF8.GetBytes(supplied));
    }
}
