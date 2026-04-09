using System.Configuration;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Http;

namespace SESARWebHook.API.Controllers
{
    /// <summary>
    /// Controller for managing and querying connectors
    /// </summary>
    [RoutePrefix("api/connectors")]
    public class ConnectorsController : ApiController
    {
        /// <summary>
        /// Gets a list of all available connectors
        /// GET /api/connectors
        /// </summary>
        [HttpGet]
        [Route("")]
        public IHttpActionResult GetConnectors()
        {
            var registry = WebApiConfig.ConnectorRegistry;
            var connectors = registry.GetConnectorInfos().ToList();

            // Add enabled status from configuration
            foreach (var connector in connectors)
            {
                var enabledSetting = ConfigurationManager.AppSettings[$"Connector:{connector.ConnectorId}:Enabled"];
                connector.IsEnabled = !string.IsNullOrEmpty(enabledSetting) &&
                                     bool.TryParse(enabledSetting, out var enabled) && enabled;
            }

            return Ok(connectors);
        }

        /// <summary>
        /// Gets information about a specific connector
        /// GET /api/connectors/{connectorId}
        /// </summary>
        [HttpGet]
        [Route("{connectorId}")]
        public IHttpActionResult GetConnector(string connectorId)
        {
            var registry = WebApiConfig.ConnectorRegistry;

            if (!registry.ConnectorExists(connectorId))
            {
                return NotFound();
            }

            var connector = registry.CreateConnector(connectorId);
            var enabledSetting = ConfigurationManager.AppSettings[$"Connector:{connectorId}:Enabled"];
            var isEnabled = !string.IsNullOrEmpty(enabledSetting) &&
                           bool.TryParse(enabledSetting, out var enabled) && enabled;

            return Ok(new
            {
                connector.ConnectorId,
                connector.DisplayName,
                connector.Description,
                connector.Version,
                connector.RequiredConfigurationKeys,
                IsEnabled = isEnabled
            });
        }

        /// <summary>
        /// Tests the connection for a specific connector
        /// POST /api/connectors/{connectorId}/test
        /// </summary>
        [HttpPost]
        [Route("{connectorId}/test")]
        public async Task<IHttpActionResult> TestConnector(string connectorId)
        {
            var registry = WebApiConfig.ConnectorRegistry;

            if (!registry.ConnectorExists(connectorId))
            {
                return NotFound();
            }

            var settings = WebApiConfig.GetConnectorSettings(connectorId);
            var connector = registry.GetOrCreateConnector(connectorId, settings);

            try
            {
                var isValid = await connector.ValidateConfigurationAsync(settings);
                if (!isValid)
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "Configuration validation failed",
                        ConnectorId = connectorId
                    });
                }

                var connectionOk = await connector.TestConnectionAsync();
                return Ok(new
                {
                    Success = connectionOk,
                    Message = connectionOk ? "Connection successful" : "Connection failed",
                    ConnectorId = connectorId
                });
            }
            catch (System.Exception ex)
            {
                return Ok(new
                {
                    Success = false,
                    Message = "Connection test failed",
                    Error = ex.Message,
                    ConnectorId = connectorId
                });
            }
        }
    }
}
