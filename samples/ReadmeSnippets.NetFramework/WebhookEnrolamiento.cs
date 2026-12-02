using System.IO;
using System.Web;
using Enrolamiento;

namespace ReadmeSnippets.NetFramework
{
    #region readme
    public class WebhookEnrolamiento : IHttpHandler
    {
        public bool IsReusable => true;

        public void ProcessRequest(HttpContext context)
        {
            var request = context.Request;
            byte[] cuerpo;
            using (var memoria = new MemoryStream())
            {
                request.InputStream.Position = 0;
                request.InputStream.CopyTo(memoria);
                cuerpo = memoria.ToArray();
            }

            try
            {
                // Request.Headers es un NameValueCollection: devuelve null si la cabecera no vino.
                var evento = Webhooks.Verificar(cuerpo, n => request.Headers[n]);
                context.Response.StatusCode = 204;
                if (evento.Evento == "certificacion.finalizada")
                {
                    // Deduplique por evento.Cuerpo.GetProperty("id") y procese el aviso.
                }
            }
            catch (ErrorDeFirma)
            {
                context.Response.StatusCode = 400;
            }
        }
    }
    #endregion
}
