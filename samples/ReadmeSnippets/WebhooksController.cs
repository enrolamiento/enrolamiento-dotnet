using System;
using System.IO;
using System.Threading.Tasks;
using Enrolamiento;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace ReadmeSnippets
{
    #region readme
    [ApiController]
    [Route("webhooks/enrolamiento")]
    public class WebhooksController : ControllerBase
    {
        [HttpPost]
        public async Task<IActionResult> Recibir()
        {
            // El cuerpo crudo, byte a byte: no use [FromBody], que lo parsea antes de verificar la firma.
            Request.EnableBuffering();
            using var cuerpo = new MemoryStream();
            await Request.Body.CopyToAsync(cuerpo);
            Request.Body.Position = 0;

            EventoWebhook evento;
            try
            {
                // Lee el secreto de ENROLAMIENTO_WEBHOOK_SECRETO.
                evento = Webhooks.Verificar(cuerpo.ToArray(), n => Request.Headers[n]);
            }
            catch (ErrorDeFirma)
            {
                return BadRequest();
            }

            if (evento.Evento == "certificacion.finalizada")
            {
                Console.WriteLine("Certificación terminada: " + evento.Cuerpo.GetProperty("rut").GetString());
            }
            return NoContent();
        }
    }
    #endregion
}
