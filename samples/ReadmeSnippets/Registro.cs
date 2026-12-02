using Enrolamiento;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace ReadmeSnippets
{
    internal static class Registro
    {
        public static void UnaSolaInstancia(WebApplicationBuilder builder)
        {
            #region readme
            // Program.cs: un cliente para toda la aplicación. Es seguro usarlo desde varios hilos a la vez.
            builder.Services.AddSingleton(new ClienteEnrolamiento(new OpcionesCliente { Ambiente = Ambiente.Homologacion }));
            #endregion
        }

        public static void ConIHttpClientFactory(WebApplicationBuilder builder)
        {
            #region readme
            // Un cliente tipado de IHttpClientFactory: el HttpClient y sus handlers los administra la fábrica.
            builder.Services.AddHttpClient("enrolamiento")
                .AddTypedClient((http, servicios) => new ClienteEnrolamiento(new OpcionesCliente
                {
                    Ambiente = Ambiente.Homologacion,
                    HttpClient = http,
                }));
            #endregion
        }
    }
}
