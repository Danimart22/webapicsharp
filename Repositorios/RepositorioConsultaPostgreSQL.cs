using System;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using System.Collections.Generic;
using Npgsql;
using webapicsharp.Repositorios.Abstracciones;
using webapicsharp.Servicios.Abstracciones;

namespace webapicsharp.Repositorios.RepositorioConsultaPostgreSQL
{
    public class RepositorioConsultaPostgreSQL : IRepositorioConsultas
    {
        private readonly IProveedorConexion _stringConexion;

        public RepositorioConsultaPostgreSQL(IProveedorConexion proveedorConexion)
        {
            _stringConexion = proveedorConexion ?? throw new ArgumentNullException(
                nameof(proveedorConexion),
                "IProveedor no puede ser null, verifica el registro en Program.cs"
            );
        }

        public async Task<DataTable> EjecutarConsultaParametrizadaAsync(
            string consultaSQL,
            List<DbParameter>? parametros
        )
        {
            if (string.IsNullOrWhiteSpace(consultaSQL))
                throw new ArgumentException("La consulta SQL no puede estar vacía.", nameof(consultaSQL));

            var dataTable = new DataTable();
            try
            {
                string cadenaConexion = _stringConexion.ObtenerCadenaConexion();
                using var conexion = new NpgsqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                using var comando = new NpgsqlCommand(consultaSQL, conexion);
                comando.CommandTimeout = 30;

                if (parametros != null && parametros.Count > 0)
                {
                    foreach (var parametro in parametros)
                    {
                        if (string.IsNullOrWhiteSpace(parametro.ParameterName))
                            throw new ArgumentException("Parámetro con nombre vacío encontrado");


                        if (parametro is NpgsqlParameter npgsqlParam)
                        {
                            comando.Parameters.Add(npgsqlParam);
                        }
                        else
                        {
                            comando.Parameters.Add(new NpgsqlParameter
                            {
                                ParameterName = parametro.ParameterName,
                                Value = parametro.Value ?? DBNull.Value
                            });
                        }
                    }
                }

                using var lector = await comando.ExecuteReaderAsync();
                dataTable.Load(lector);
                return dataTable;
            }
            catch (NpgsqlException ex)
            {
                string mensajeError = ex.SqlState switch
                {
                    "42601" => "Error de sintaxis en la consulta SQL",
                    "42P01" => "La tabla especificada no existe",
                    "42703" => "Columna desconocida en la consulta",
                    _ => $"Error PostgreSQL (SQLSTATE {ex.SqlState}): {ex.Message}"
                };
                throw new InvalidOperationException($"Error al ejecutar la consulta en PostgreSQL: {mensajeError}", ex);
            }
        }

        public async Task<(bool esValida, string? mensajeError)> ValidarConsultaAsync(
            string consultaSql,
            List<DbParameter>? parametros
        )
        {
            if (string.IsNullOrWhiteSpace(consultaSql))
                return (false, "La consulta no puede estar vacía");

            try
            {
                string cadenaConexion = _stringConexion.ObtenerCadenaConexion();
                using var conexion = new NpgsqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                using var comando = new NpgsqlCommand(consultaSql, conexion);
                comando.CommandTimeout = 5;

                if (parametros != null)
                {
                    foreach (var parametro in parametros)
                    {
                        var np = parametro as NpgsqlParameter
                            ?? new NpgsqlParameter(parametro.ParameterName, parametro.Value ?? DBNull.Value);

                        comando.Parameters.Add(np);
                    }
                }

                await comando.PrepareAsync();
                return (true, null);
            }
            catch (NpgsqlException ex)
            {
                return (false, $"Error PostgreSQL (SQLSTATE {ex.SqlState}): {ex.Message}");
            }
            catch (Exception ex)
            {
                return (false, $"Error inesperado en la validación: {ex.Message}");
            }
        }

        public async Task<DataTable> EjecutarProcedimientoAlmacenadoAsync(
            string nombreSP,
            List<DbParameter>? parametros
        )
        {
            if (string.IsNullOrWhiteSpace(nombreSP))
                throw new ArgumentException("El nombre del procedimiento almacenado NO puede ir vacío", nameof(nombreSP));

            var dataTable = new DataTable();
            try
            {
                string cadenaConexion = _stringConexion.ObtenerCadenaConexion();
                using var conexion = new NpgsqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                using var comando = new NpgsqlCommand(nombreSP, conexion);
                comando.CommandType = CommandType.StoredProcedure;
                comando.CommandTimeout = 30;

                if (parametros != null && parametros.Count > 0)
                {
                    foreach (var parametro in parametros)
                    {
                        if (string.IsNullOrWhiteSpace(parametro.ParameterName))
                            throw new ArgumentException("Parámetro con nombre vacío encontrado");

                        var np = parametro as NpgsqlParameter
                            ?? new NpgsqlParameter(parametro.ParameterName, parametro.Value ?? DBNull.Value);

                        comando.Parameters.Add(np);
                    }
                }

                using var lector = await comando.ExecuteReaderAsync();
                dataTable.Load(lector);
                return dataTable;
            }
            catch (NpgsqlException ex)
            {
                throw new InvalidOperationException(
                    $"Error al ejecutar procedimiento almacenado '{nombreSP}': {ex.Message}", ex
                );
            }
        }

        public async Task<string?> ObtenerEsquemaTablaAsync(string nombreTabla, string esquemaPredeterminado)
        {
            if (string.IsNullOrWhiteSpace(nombreTabla))
                throw new ArgumentException("El nombre de la tabla no puede estar vacío.", nameof(nombreTabla));

            try
            {
                string cadenaConexion = _stringConexion.ObtenerCadenaConexion();
                using var conexion = new NpgsqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                string consultaSql = @"
                    SELECT table_schema
                    FROM information_schema.tables
                    WHERE table_name = @nombreTabla
                    ORDER BY 
                        CASE WHEN table_schema = @esquema THEN 0 ELSE 1 END,
                        table_schema
                    LIMIT 1";

                using var comando = new NpgsqlCommand(consultaSql, conexion);
                comando.Parameters.AddWithValue("@nombreTabla", nombreTabla);
                comando.Parameters.AddWithValue("@esquema", esquemaPredeterminado);

                var resultado = await comando.ExecuteScalarAsync();
                return resultado?.ToString();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Error al buscar esquema para tabla '{nombreTabla}': {ex.Message}", ex);
            }
        }

        public async Task<DataTable> ObtenerEstructuraTablaAsync(string nombreTabla, string esquema)
        {
            if (string.IsNullOrWhiteSpace(nombreTabla))
                throw new ArgumentException("El nombre de la tabla no puede estar vacío.", nameof(nombreTabla));

            var dataTable = new DataTable();
            try
            {
                string cadenaConexion = _stringConexion.ObtenerCadenaConexion();
                using var conexion = new NpgsqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                string consultaSql = @"
                    SELECT column_name AS Nombre,
                           data_type AS TipoSql,
                           character_maximum_length AS Longitud,
                           is_nullable AS Nullable,
                           column_default AS ValorDefecto
                    FROM information_schema.columns
                    WHERE table_name = @nombreTabla AND table_schema = @esquema
                    ORDER BY ordinal_position";

                using var comando = new NpgsqlCommand(consultaSql, conexion);
                comando.Parameters.AddWithValue("@nombreTabla", nombreTabla);
                comando.Parameters.AddWithValue("@esquema", esquema);

                using var lector = await comando.ExecuteReaderAsync();
                dataTable.Load(lector);
                return dataTable;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Error al obtener estructura de tabla '{esquema}.{nombreTabla}': {ex.Message}", ex
                );
            }
        }

        public async Task<DataTable> ObtenerEstructuraBaseDatosAsync(string? nombreBD)
        {
            var dataTable = new DataTable();
            try
            {
                string cadenaConexion = _stringConexion.ObtenerCadenaConexion();
                using var conexion = new NpgsqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                string consultaSql = @"
                    SELECT t.table_schema AS Esquema,
                           t.table_name AS Tabla,
                           c.column_name AS Columna,
                           c.data_type AS TipoDato,
                           c.character_maximum_length AS LongitudMaxima,
                           c.is_nullable AS Nullable,
                           c.ordinal_position AS Posicion
                    FROM information_schema.tables t
                    INNER JOIN information_schema.columns c
                        ON t.table_schema = c.table_schema AND t.table_name = c.table_name
                    WHERE t.table_type = 'BASE TABLE'
                    ORDER BY t.table_schema, t.table_name, c.ordinal_position";

                using var comando = new NpgsqlCommand(consultaSql, conexion);
                using var lector = await comando.ExecuteReaderAsync();
                dataTable.Load(lector);
                return dataTable;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Error al obtener estructura de base de datos: {ex.Message}", ex);
            }
        }
    }
}
