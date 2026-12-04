using System;
using System.Security.Cryptography;
using System.Text;
using Hangfire.Dashboard;
using Microsoft.Net.Http.Headers;

namespace ProjectManagement.Web.Host.Startup
{
    /// <summary>
    /// Protects the Hangfire Dashboard with HTTP Basic authentication.
    /// Hangfire's default filter only admits local requests, and behind a reverse proxy
    /// on the same host every request looks local, so the dashboard would be public.
    /// </summary>
    public class HangfireDashboardAuthorizationFilter : IDashboardAuthorizationFilter
    {
        private const string BasicScheme = "Basic ";
        private const string Challenge = "Basic realm=\"Hangfire Dashboard\", charset=\"UTF-8\"";

        private readonly byte[] _usernameHash;
        private readonly byte[] _passwordHash;

        public HangfireDashboardAuthorizationFilter(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username))
            {
                throw new ArgumentException("Hangfire dashboard username is required.", nameof(username));
            }
            if (string.IsNullOrWhiteSpace(password))
            {
                throw new ArgumentException("Hangfire dashboard password is required.", nameof(password));
            }

            _usernameHash = Hash(username);
            _passwordHash = Hash(password);
        }

        public bool Authorize(DashboardContext context)
        {
            var httpContext = context.GetHttpContext();

            if (HasValidCredentials(httpContext.Request.Headers[HeaderNames.Authorization]))
            {
                return true;
            }

            // Hangfire answers 401 when this returns false; the challenge makes the browser ask for credentials.
            httpContext.Response.Headers[HeaderNames.WWWAuthenticate] = Challenge;
            return false;
        }

        private bool HasValidCredentials(string authorizationHeader)
        {
            if (string.IsNullOrEmpty(authorizationHeader)
                || !authorizationHeader.StartsWith(BasicScheme, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string credentials;
            try
            {
                var encoded = authorizationHeader.Substring(BasicScheme.Length).Trim();
                credentials = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            }
            catch (FormatException)
            {
                return false;
            }

            var separator = credentials.IndexOf(':');
            if (separator < 0)
            {
                return false;
            }

            // Compare fixed-length hashes in constant time so neither value nor length leaks through timing.
            var usernameMatches = CryptographicOperations.FixedTimeEquals(Hash(credentials.Substring(0, separator)), _usernameHash);
            var passwordMatches = CryptographicOperations.FixedTimeEquals(Hash(credentials.Substring(separator + 1)), _passwordHash);
            return usernameMatches & passwordMatches;
        }

        private static byte[] Hash(string value)
        {
            using (var sha256 = SHA256.Create())
            {
                return sha256.ComputeHash(Encoding.UTF8.GetBytes(value));
            }
        }
    }
}
