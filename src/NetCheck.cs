using System;
using System.Net;

namespace GhostDpi
{
    /// <summary>Connectivity checks.</summary>
    internal static class NetCheck
    {
        private const int TimeoutMs = 7000;

        public static bool DiscordReachable()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var request = (HttpWebRequest)WebRequest.Create("https://discord.com/");
                request.Method = "HEAD";
                request.Timeout = TimeoutMs;
                using (request.GetResponse())
                {
                    return true;
                }
            }
            catch (WebException ex)
            {
                // even an HTTP error status means the site is reachable
                return ex.Response != null;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
