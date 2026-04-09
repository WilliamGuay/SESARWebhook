using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using SESARWebHook.Connectors.Dynamics;
using SESARWebHook.Connectors.FileSystem;
using SESARWebHook.Connectors.SharePoint;
using SESARWebHook.Connectors.ZohoCRM;
using SESARWebHook.Core.Configuration;
using SESARWebHook.Core.Connectors;
using SESARWebHook.Core.Services;
using System;
using System.Web.Http;

namespace SESARWebHook.API
{
    public static class WebApiConfig
    {
        public static ConnectorRegistry ConnectorRegistry { get; private set; }
        public static HandlerRegistry HandlerRegistry { get; private set; }
        public static GenericConnector GenericConnector { get; private set; }
        public static WebhookProcessor WebhookProcessor { get; private set; }
        public static bool IsInitialized { get; private set; }
        public static string InitializationError { get; private set; }

        public static void Register(HttpConfiguration config)
        {
            // Initialize the connector registry
            InitializeConnectors();

            // Configure JSON serializer to match SESAR's format
            var jsonSettings = config.Formatters.JsonFormatter.SerializerSettings;
            jsonSettings.ContractResolver = new DefaultContractResolver(); // Preserve PascalCase
            jsonSettings.NullValueHandling = NullValueHandling.Ignore;

            // Web API routes
            config.MapHttpAttributeRoutes();

            config.Routes.MapHttpRoute(
                name: "DefaultApi",
                routeTemplate: "api/{controller}/{action}/{id}",
                defaults: new { id = RouteParameter.Optional }
            );

            // Use JSON by default
            config.Formatters.JsonFormatter.SupportedMediaTypes
                .Add(new System.Net.Http.Headers.MediaTypeHeaderValue("text/html"));
        }

        private static void InitializeConnectors()
        {
            ConnectorRegistry = new ConnectorRegistry();
            HandlerRegistry = new HandlerRegistry();

            // Register all available built-in connectors
            ConnectorRegistry.RegisterConnector<FileSystemConnector>();
            ConnectorRegistry.RegisterConnector<ZohoCRMConnector>();
            ConnectorRegistry.RegisterConnector<SharePointConnector>();
            ConnectorRegistry.RegisterConnector<DynamicsConnector>();

            // Register the Generic Connector (for custom client handlers)
            GenericConnector = new GenericConnector(HandlerRegistry);
            ConnectorRegistry.RegisterConnector("generic", typeof(GenericConnector));
            ConnectorRegistry.PreCacheConnectorInstance("generic", GenericConnector);

            // Scan for custom handler DLLs in the /Handlers/ folder
            var handlersPath = WebHookConfigHelper.HandlersPath;
            HandlerRegistry.ScanForHandlers(handlersPath);

            try
            {
                // Initialize the webhook processor with protected keys
                var key = WebHookConfigHelper.WebHookKey;
                var iv = WebHookConfigHelper.WebHookIV;

                if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(iv))
                {
                    WebhookProcessor = new WebhookProcessor(ConnectorRegistry, key, iv);
                    IsInitialized = true;
                }
                else
                {
                    var keyStatus = string.IsNullOrEmpty(key) ? "MANQUANTE" : "OK";
                    var ivStatus = string.IsNullOrEmpty(iv) ? "MANQUANT" : "OK";
                    InitializationError = $"Clés WebHook non trouvées dans connectors.secrets.json. " +
                        $"WebHookEncryptionKey={keyStatus}, WebHookEncryptionIV={ivStatus}. " +
                        $"Vérifiez que le fichier existe et contient ces clés.";
                    IsInitialized = false;
                }
            }
            catch (Exception ex)
            {
                InitializationError = $"Erreur d'initialisation des secrets: {ex.GetType().Name}: {ex.Message}";
                if (ex.InnerException != null)
                {
                    InitializationError += $" | Inner: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}";
                }
                IsInitialized = false;
            }

            // Initialize the Generic Connector with its settings
            try
            {
                var genericSettings = GetConnectorSettings("generic");
                GenericConnector.Initialize(genericSettings);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning($"GenericConnector initialization warning: {ex.Message}");
            }
        }

        /// <summary>
        /// Gets connector settings from configuration (with decryption of sensitive values)
        /// </summary>
        public static System.Collections.Generic.Dictionary<string, string> GetConnectorSettings(string connectorId)
        {
            return WebHookConfigHelper.GetConnectorSettings(connectorId);
        }
    }
}
