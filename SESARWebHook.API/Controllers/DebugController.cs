using Newtonsoft.Json;
using SecureExchangesSDK.Models.Messenging;
using SESARWebHook.Core.Models;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Threading.Tasks;
using System.Web.Http;

namespace SESARWebHook.API.Controllers
{
    /// <summary>
    /// Controller for debugging and testing connectors/handlers locally.
    /// Bypasses SESAR encryption so you can send raw StoreManifest JSON.
    ///
    /// IMPORTANT: Only active when EnableDebugEndpoints=true in Web.config.
    /// NEVER enable in production.
    /// </summary>
    [RoutePrefix("api/debug")]
    public class DebugController : ApiController
    {
        private static bool IsDebugEnabled
        {
            get
            {
                var setting = ConfigurationManager.AppSettings["EnableDebugEndpoints"];
                return !string.IsNullOrEmpty(setting) &&
                       setting.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// Test a connector with raw (unencrypted) manifest JSON.
        /// POST /api/debug/connector/{connectorId}
        /// Body: { StoreManifest JSON }
        /// </summary>
        [HttpPost]
        [Route("connector/{connectorId}")]
        public async Task<IHttpActionResult> DebugConnector(
            string connectorId,
            [FromBody] StoreManifest manifest)
        {
            if (!IsDebugEnabled)
            {
                return BadRequest("Debug endpoints are disabled. Set EnableDebugEndpoints=true in Web.config.");
            }

            if (manifest == null)
            {
                return BadRequest("Request body must be a valid StoreManifest JSON.");
            }

            try
            {
                var settings = WebApiConfig.GetConnectorSettings(connectorId);
                var connector = WebApiConfig.ConnectorRegistry.GetOrCreateConnector(connectorId, settings);

                if (connector == null)
                {
                    return NotFound();
                }

                var context = new WebhookContext
                {
                    ConnectorId = connectorId,
                    RawPayload = JsonConvert.SerializeObject(manifest),
                    Metadata = new Dictionary<string, object>
                    {
                        { "DebugMode", true }
                    }
                };

                // ← METS TON BREAKPOINT ICI pour debugger ton connecteur
                var result = await connector.ProcessManifestAsync(manifest, context);

                return Ok(result);
            }
            catch (Exception ex)
            {
                return InternalServerError(ex);
            }
        }

        /// <summary>
        /// Test a custom handler with raw (unencrypted) manifest JSON.
        /// POST /api/debug/handler/{handlerId}
        /// Body: { StoreManifest JSON }
        /// </summary>
        [HttpPost]
        [Route("handler/{handlerId}")]
        public async Task<IHttpActionResult> DebugHandler(
            string handlerId,
            [FromBody] StoreManifest manifest)
        {
            if (!IsDebugEnabled)
            {
                return BadRequest("Debug endpoints are disabled. Set EnableDebugEndpoints=true in Web.config.");
            }

            if (manifest == null)
            {
                return BadRequest("Request body must be a valid StoreManifest JSON.");
            }

            var handlerRegistry = WebApiConfig.HandlerRegistry;
            if (handlerRegistry == null || !handlerRegistry.HandlerExists(handlerId))
            {
                return NotFound();
            }

            var genericConnector = WebApiConfig.GenericConnector;
            if (genericConnector == null)
            {
                return InternalServerError(new Exception("Generic connector not initialized."));
            }

            try
            {
                var context = new WebhookContext
                {
                    ConnectorId = handlerId,
                    RawPayload = JsonConvert.SerializeObject(manifest),
                    Metadata = new Dictionary<string, object>
                    {
                        { "HandlerId", handlerId },
                        { "DebugMode", true }
                    }
                };

                // ← METS TON BREAKPOINT ICI pour debugger ton handler
                var result = await genericConnector.ProcessManifestAsync(manifest, context);

                return Ok(result);
            }
            catch (Exception ex)
            {
                return InternalServerError(ex);
            }
        }

        /// <summary>
        /// Returns a sample StoreManifest JSON for testing.
        /// GET /api/debug/sample-manifest
        /// Copy-paste the result into Postman/curl for testing your connector.
        /// </summary>
        [HttpGet]
        [Route("sample-manifest")]
        public IHttpActionResult GetSampleManifest()
        {
            if (!IsDebugEnabled)
            {
                return BadRequest("Debug endpoints are disabled. Set EnableDebugEndpoints=true in Web.config.");
            }

            var sample = new StoreManifest();

            return Ok(new
            {
                Instructions = new
                {
                    Step1 = "Copy the SampleManifest JSON below",
                    Step2 = "POST it to /api/debug/connector/filesystem (or your connector ID)",
                    Step3 = "Set breakpoints in your ProcessManifestAsync method",
                    ContentType = "application/json"
                },
                SampleManifest = sample
            });
        }
    }
}
