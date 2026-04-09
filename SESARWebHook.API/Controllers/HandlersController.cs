using SESARWebHook.Core.Configuration;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Http;

namespace SESARWebHook.API.Controllers
{
    /// <summary>
    /// Controller for managing and querying custom webhook handlers.
    /// Handlers are IWebhookHandler implementations loaded from the /Handlers/ folder.
    /// </summary>
    [RoutePrefix("api/handlers")]
    public class HandlersController : ApiController
    {
        /// <summary>
        /// Gets a list of all available handlers
        /// GET /api/handlers
        /// </summary>
        [HttpGet]
        [Route("")]
        public IHttpActionResult GetHandlers()
        {
            var registry = WebApiConfig.HandlerRegistry;
            if (registry == null)
            {
                return Ok(new { Handlers = new object[0], Message = "Handler registry not initialized" });
            }

            var handlers = registry.GetHandlerInfos().Select(h => new
            {
                h.HandlerId,
                h.DisplayName,
                h.Description,
                h.Version,
                IsEnabled = WebHookConfigHelper.IsHandlerEnabled(h.HandlerId),
                WebhookUrl = $"/api/webhook/handler/{h.HandlerId}"
            }).ToList();

            return Ok(handlers);
        }

        /// <summary>
        /// Gets information about a specific handler
        /// GET /api/handlers/{handlerId}
        /// </summary>
        [HttpGet]
        [Route("{handlerId}")]
        public IHttpActionResult GetHandler(string handlerId)
        {
            var registry = WebApiConfig.HandlerRegistry;
            if (registry == null || !registry.HandlerExists(handlerId))
            {
                return NotFound();
            }

            var handler = registry.CreateHandler(handlerId);
            if (handler == null)
            {
                return NotFound();
            }

            return Ok(new
            {
                handler.HandlerId,
                handler.DisplayName,
                handler.Description,
                handler.Version,
                IsEnabled = WebHookConfigHelper.IsHandlerEnabled(handlerId),
                WebhookUrl = $"/api/webhook/handler/{handlerId}"
            });
        }

        /// <summary>
        /// Tests the connection for a specific handler
        /// POST /api/handlers/{handlerId}/test
        /// </summary>
        [HttpPost]
        [Route("{handlerId}/test")]
        public async Task<IHttpActionResult> TestHandler(string handlerId)
        {
            var registry = WebApiConfig.HandlerRegistry;
            if (registry == null || !registry.HandlerExists(handlerId))
            {
                return NotFound();
            }

            var settings = WebHookConfigHelper.GetHandlerSettings(handlerId);
            var handler = registry.GetOrCreateHandler(handlerId, settings);

            if (handler == null)
            {
                return Ok(new
                {
                    Success = false,
                    Message = "Failed to create handler instance",
                    HandlerId = handlerId
                });
            }

            try
            {
                var isValid = await handler.ValidateConfigurationAsync(settings);
                if (!isValid)
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "Configuration validation failed",
                        HandlerId = handlerId
                    });
                }

                var connectionOk = await handler.TestConnectionAsync();
                return Ok(new
                {
                    Success = connectionOk,
                    Message = connectionOk ? "Connection successful" : "Connection failed",
                    HandlerId = handlerId
                });
            }
            catch (System.Exception ex)
            {
                return Ok(new
                {
                    Success = false,
                    Message = "Connection test failed",
                    Error = ex.Message,
                    HandlerId = handlerId
                });
            }
        }

        /// <summary>
        /// Forces a rescan of the handlers folder
        /// POST /api/handlers/rescan
        /// </summary>
        [HttpPost]
        [Route("rescan")]
        public IHttpActionResult RescanHandlers()
        {
            var registry = WebApiConfig.HandlerRegistry;
            if (registry == null)
            {
                return InternalServerError(new System.Exception("Handler registry not initialized"));
            }

            registry.Rescan();

            var handlers = registry.GetAvailableHandlerIds().ToList();
            return Ok(new
            {
                Success = true,
                Message = $"Rescan complete. Found {handlers.Count} handler(s).",
                Handlers = handlers
            });
        }
    }
}
