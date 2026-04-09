using SESARWebHook.Core.Configuration;
using System;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Http;

namespace SESARWebHook.API.Controllers
{
    /// <summary>
    /// Health check and status controller
    /// </summary>
    [RoutePrefix("api/health")]
    public class HealthController : ApiController
    {
        /// <summary>
        /// Simple health check endpoint
        /// GET /api/health
        /// </summary>
        [HttpGet]
        [Route("")]
        public IHttpActionResult HealthCheck()
        {
            return Ok(new
            {
                Status = "Healthy",
                Timestamp = DateTime.UtcNow
            });
        }

        /// <summary>
        /// Detailed status endpoint with diagnostics
        /// GET /api/health/status
        /// </summary>
        [HttpGet]
        [Route("status")]
        public IHttpActionResult Status()
        {
            var registry = WebApiConfig.ConnectorRegistry;
            var processor = WebApiConfig.WebhookProcessor;

            var connectorIds = registry.GetAvailableConnectorIds().ToList();
            var enabledConnectors = connectorIds.Where(id =>
            {
                var setting = ConfigurationManager.AppSettings[$"Connector:{id}:Enabled"];
                return !string.IsNullOrEmpty(setting) && bool.TryParse(setting, out var enabled) && enabled;
            }).ToList();

            // Diagnostics pour le fichier secrets
            var secretsPath = ConfigurationManager.AppSettings["ConnectorsSecretsPath"];
            if (string.IsNullOrEmpty(secretsPath))
            {
                secretsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "connectors.secrets.json");
            }

            var secretsDiag = new
            {
                ExpectedPath = secretsPath,
                FileExists = File.Exists(secretsPath),
                AppBaseDirectory = AppDomain.CurrentDomain.BaseDirectory,
                FileEntropyConfigured = !string.IsNullOrEmpty(ConfigurationManager.AppSettings["FileEntropy"]),
                DataProtectionScope = ConfigurationManager.AppSettings["DataProtectionScope"] ?? "CurrentUser (default)",
                IISUser = Environment.UserName,
                MachineName = Environment.MachineName
            };

            return Ok(new
            {
                Status = "Healthy",
                Timestamp = DateTime.UtcNow,
                Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(),
                Configuration = new
                {
                    ProcessorInitialized = processor != null,
                    InitializationError = WebApiConfig.InitializationError,
                    DefaultConnector = ConfigurationManager.AppSettings["DefaultConnectorId"] ?? "filesystem",
                    DetailedLogging = ConfigurationManager.AppSettings["EnableDetailedLogging"] ?? "false"
                },
                SecretsDiagnostics = secretsDiag,
                Connectors = new
                {
                    Total = connectorIds.Count,
                    Enabled = enabledConnectors.Count,
                    Available = connectorIds,
                    EnabledList = enabledConnectors
                }
            });
        }
    }
}
