using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace SESARWebHook.Core.Auth
{
    /// <summary>
    /// Helper pour l'authentification par API Key.
    ///
    /// Supporte plusieurs méthodes d'envoi de l'API Key :
    /// - Header personnalisé (X-API-Key, Authorization, etc.)
    /// - Query string parameter
    /// - Basic Auth (username:apikey ou apikey:)
    ///
    /// EXEMPLE D'UTILISATION :
    /// <code>
    /// // API Key dans un header
    /// var auth = ApiKeyHelper.InHeader("X-API-Key", "your-api-key");
    ///
    /// // API Key en Bearer token
    /// var auth = ApiKeyHelper.AsBearer("your-api-key");
    ///
    /// // Appliquer à une requête
    /// var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example.com/data");
    /// auth.ApplyTo(request);
    /// </code>
    /// </summary>
    public class ApiKeyHelper
    {
        private readonly ApiKeyLocation _location;
        private readonly string _keyName;
        private readonly string _keyValue;
        private readonly string _username; // Pour Basic auth

        private ApiKeyHelper(ApiKeyLocation location, string keyName, string keyValue, string username = null)
        {
            _location = location;
            _keyName = keyName;
            _keyValue = keyValue ?? throw new ArgumentNullException(nameof(keyValue));
            _username = username;
        }

        /// <summary>
        /// Crée un helper qui envoie l'API Key dans un header HTTP.
        /// </summary>
        /// <param name="headerName">Nom du header (ex: X-API-Key, Api-Key, Authorization)</param>
        /// <param name="apiKey">Valeur de l'API Key</param>
        public static ApiKeyHelper InHeader(string headerName, string apiKey)
        {
            return new ApiKeyHelper(ApiKeyLocation.Header, headerName, apiKey);
        }

        /// <summary>
        /// Crée un helper qui envoie l'API Key comme Bearer token.
        /// Header: Authorization: Bearer {apiKey}
        /// </summary>
        public static ApiKeyHelper AsBearer(string apiKey)
        {
            return new ApiKeyHelper(ApiKeyLocation.Bearer, null, apiKey);
        }

        /// <summary>
        /// Crée un helper qui envoie l'API Key dans le query string.
        /// URL: https://api.example.com/data?{paramName}={apiKey}
        /// </summary>
        /// <param name="paramName">Nom du paramètre (ex: api_key, key, token)</param>
        /// <param name="apiKey">Valeur de l'API Key</param>
        public static ApiKeyHelper InQueryString(string paramName, string apiKey)
        {
            return new ApiKeyHelper(ApiKeyLocation.QueryString, paramName, apiKey);
        }

        /// <summary>
        /// Crée un helper qui envoie l'API Key en Basic Auth.
        /// Header: Authorization: Basic base64(username:apiKey)
        /// </summary>
        /// <param name="username">Username (peut être vide ou l'API key elle-même selon l'API)</param>
        /// <param name="apiKey">API Key (utilisé comme password)</param>
        public static ApiKeyHelper AsBasicAuth(string username, string apiKey)
        {
            return new ApiKeyHelper(ApiKeyLocation.BasicAuth, null, apiKey, username);
        }

        /// <summary>
        /// Crée un helper Basic Auth où l'API Key est le username (password vide).
        /// Utilisé par certaines APIs comme Stripe.
        /// </summary>
        public static ApiKeyHelper AsBasicAuthUsername(string apiKey)
        {
            return new ApiKeyHelper(ApiKeyLocation.BasicAuth, null, "", apiKey);
        }

        /// <summary>
        /// Applique l'authentification à une requête HTTP.
        /// </summary>
        public void ApplyTo(HttpRequestMessage request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            switch (_location)
            {
                case ApiKeyLocation.Header:
                    request.Headers.TryAddWithoutValidation(_keyName, _keyValue);
                    break;

                case ApiKeyLocation.Bearer:
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _keyValue);
                    break;

                case ApiKeyLocation.BasicAuth:
                    var credentials = $"{_username ?? ""}:{_keyValue}";
                    var base64 = Convert.ToBase64String(Encoding.ASCII.GetBytes(credentials));
                    request.Headers.Authorization = new AuthenticationHeaderValue("Basic", base64);
                    break;

                case ApiKeyLocation.QueryString:
                    var uriBuilder = new UriBuilder(request.RequestUri);
                    var query = System.Web.HttpUtility.ParseQueryString(uriBuilder.Query);
                    query[_keyName] = _keyValue;
                    uriBuilder.Query = query.ToString();
                    request.RequestUri = uriBuilder.Uri;
                    break;
            }
        }

        /// <summary>
        /// Applique l'authentification à un HttpClient (pour les headers par défaut).
        /// Note: Ne fonctionne que pour Header et Bearer.
        /// </summary>
        public void ApplyTo(HttpClient client)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));

            switch (_location)
            {
                case ApiKeyLocation.Header:
                    client.DefaultRequestHeaders.TryAddWithoutValidation(_keyName, _keyValue);
                    break;

                case ApiKeyLocation.Bearer:
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _keyValue);
                    break;

                case ApiKeyLocation.BasicAuth:
                    var credentials = $"{_username ?? ""}:{_keyValue}";
                    var base64 = Convert.ToBase64String(Encoding.ASCII.GetBytes(credentials));
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", base64);
                    break;

                case ApiKeyLocation.QueryString:
                    throw new InvalidOperationException("Cannot apply query string authentication to HttpClient. Use ApplyTo(HttpRequestMessage) instead.");
            }
        }

        /// <summary>
        /// Retourne le header d'autorisation formaté (pour Bearer et Basic).
        /// </summary>
        public AuthenticationHeaderValue GetAuthorizationHeader()
        {
            switch (_location)
            {
                case ApiKeyLocation.Bearer:
                    return new AuthenticationHeaderValue("Bearer", _keyValue);

                case ApiKeyLocation.BasicAuth:
                    var credentials = $"{_username ?? ""}:{_keyValue}";
                    var base64 = Convert.ToBase64String(Encoding.ASCII.GetBytes(credentials));
                    return new AuthenticationHeaderValue("Basic", base64);

                default:
                    return null;
            }
        }

        private enum ApiKeyLocation
        {
            Header,
            Bearer,
            QueryString,
            BasicAuth
        }
    }
}
