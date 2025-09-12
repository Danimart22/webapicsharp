using System;                                             // Para ArgumentException y ArgumentNullException
using System.Collections.Generic;                        // Para List<> y Dictionary<>
using System.Threading.Tasks;                            // Para async/await
using System.Data;                                       // Para DataTable
using System.Data.Common;                                // Para DbParameter
using Microsoft.Data.SqlClient;                         // Para SqlParameter
using System.Text.Json;                                 // Para JsonElement
using System.Text.RegularExpressions;                   // Para validaciones con Regex
using Microsoft.Extensions.Configuration;                // Para IConfiguration y acceso a appsettings.json
using webapicsharp.Servicios.Abstracciones;             // Para IServicioConsultas
using webapicsharp.Repositorios.Abstracciones;          // Para IRepositorioConsultas
using System.Linq;                                       // Para .Cast<DbParameter>()

namespace webapicsharp.Servicios
{
    public class ServicioConsultas : IServicioConsultas
    {
        private readonly IRepositorioConsultas _repositorioConsultas;
        private readonly IConfiguration _configuration;

        public ServicioConsultas(IRepositorioConsultas repositorioConsultas, IConfiguration configuration)
        {
            _repositorioConsultas = repositorioConsultas ?? throw new ArgumentNullException(
                nameof(repositorioConsultas),
                "IRepositorioConsultas no puede ser null. Verificar registro en Program.cs.");

            _configuration = configuration ?? throw new ArgumentNullException(
                nameof(configuration),
                "IConfiguration no puede ser null. Problema en configuración de ASP.NET Core.");
        }

        public (bool esValida, string? mensajeError) ValidarConsultaSQL(string consulta, string[] tablasProhibidas)
        {
            if (string.IsNullOrWhiteSpace(consulta))
                return (false, "La consulta no puede estar vacía.");

            string consultaNormalizada = consulta.Trim().ToUpperInvariant();

            if (!consultaNormalizada.StartsWith("SELECT"))
                return (false, "Solo se permiten consultas SELECT por motivos de seguridad.");

            foreach (var tabla in tablasProhibidas)
            {
                if (consulta.Contains(tabla, StringComparison.OrdinalIgnoreCase))
                    return (false, $"La consulta intenta acceder a la tabla prohibida '{tabla}'.");
            }

            return (true, null);
        }

        private List<SqlParameter> ConvertirParametrosDesdeJson(Dictionary<string, object?>? parametros)
        {
            var parametrosSQL = new List<SqlParameter>();

            if (parametros == null) return parametrosSQL;

            foreach (var parametro in parametros)
            {
                string nombre = parametro.Key.StartsWith("@") ? parametro.Key : "@" + parametro.Key;

                if (!Regex.IsMatch(nombre, @"^@\w+$"))
                    throw new ArgumentException($"Nombre de parámetro inválido: {nombre}");

                object? valor = parametro.Value switch
                {
                    JsonElement json => json.ValueKind switch
                    {
                        JsonValueKind.String => json.GetString(),
                        JsonValueKind.Number => json.TryGetInt64(out long l) ? l : json.GetDouble(),
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Null => DBNull.Value,
                        _ => json.GetRawText()
                    },
                    null => DBNull.Value,
                    _ => parametro.Value
                };

                parametrosSQL.Add(new SqlParameter(nombre, valor ?? DBNull.Value));
            }

            return parametrosSQL;
        }

        public async Task<DataTable> EjecutarConsultaParametrizadaAsync(
            string consulta,
            List<SqlParameter> parametros,
            int maximoRegistros,
            string? esquema)
        {
            var tablasProhibidas = _configuration.GetSection("TablasProhibidas").Get<string[]>() ?? Array.Empty<string>();

            var (esConsultaValida, mensajeError) = ValidarConsultaSQL(consulta, tablasProhibidas);

            if (!esConsultaValida)
                throw new UnauthorizedAccessException(mensajeError ?? "Consulta no autorizada.");

            // 🔑 Conversión explícita a DbParameter
            return await _repositorioConsultas.EjecutarConsultaParametrizadaAsync(
                consulta,
                parametros.Cast<DbParameter>().ToList()
            );
        }

        public async Task<DataTable> EjecutarConsultaParametrizadaDesdeJsonAsync(
            string consulta,
            Dictionary<string, object?>? parametros)
        {
            var parametrosSQL = ConvertirParametrosDesdeJson(parametros);

            return await EjecutarConsultaParametrizadaAsync(consulta, parametrosSQL, 10000, null);
        }

        public async Task<DataTable> EjecutarProcedimientoAlmacenadoAsync(
            string nombreSP,
            Dictionary<string, object?>? parametros,
            List<string>? camposAEncriptar)
        {
            if (string.IsNullOrWhiteSpace(nombreSP))
                throw new ArgumentException("El nombre del procedimiento almacenado no puede estar vacío.", nameof(nombreSP));

            var parametrosSQL = ConvertirParametrosConEncriptacion(parametros, camposAEncriptar);

            // 🔑 Conversión explícita a DbParameter
            return await _repositorioConsultas.EjecutarProcedimientoAlmacenadoAsync(
                nombreSP,
                parametrosSQL.Cast<DbParameter>().ToList()
            );
        }

        private List<SqlParameter> ConvertirParametrosConEncriptacion(
            Dictionary<string, object?>? parametros,
            List<string>? camposAEncriptar)
        {
            var parametrosSQL = new List<SqlParameter>();

            if (parametros == null) return parametrosSQL;

            foreach (var parametro in parametros)
            {
                string nombre = parametro.Key.StartsWith("@") ? parametro.Key : "@" + parametro.Key;

                if (!Regex.IsMatch(nombre, @"^@\w+$"))
                    throw new ArgumentException($"Nombre de parámetro inválido: {nombre}");

                object? valor = parametro.Value switch
                {
                    JsonElement json => json.ValueKind switch
                    {
                        JsonValueKind.String => json.GetString(),
                        JsonValueKind.Number => json.TryGetInt64(out long l) ? l : json.GetDouble(),
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.Null => DBNull.Value,
                        _ => json.GetRawText()
                    },
                    null => DBNull.Value,
                    _ => parametro.Value
                };

                if (camposAEncriptar != null &&
                    camposAEncriptar.Any(c => string.Equals(c, parametro.Key, StringComparison.OrdinalIgnoreCase)) &&
                    valor is string valorTexto &&
                    !string.IsNullOrWhiteSpace(valorTexto) &&
                    !valorTexto.StartsWith("$2"))
                {
                    valor = BCrypt.Net.BCrypt.HashPassword(valorTexto);
                }

                parametrosSQL.Add(new SqlParameter(nombre, valor ?? DBNull.Value));
            }

            return parametrosSQL;
        }
    }
}
