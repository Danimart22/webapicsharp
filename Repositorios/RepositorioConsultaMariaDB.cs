using System;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using System.Collections.Generic;
using MySqlConnector;
using webapicsharp.Repositorios.Abstracciones;
using webapicsharp.Servicios.Abstracciones;

namespace webapicsharp.Repositorios.RepositorioConsultaMariaDB
{
    public class RepositorioConsultaMariaDB : IRepositorioConsultas
    {
        private readonly IProveedorConexion _stringConexion;

        public RepositorioConsultaMariaDB(IProveedorConexion proveedorConexion)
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
                using var conexion = new MySqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                using var comando = new MySqlCommand(consultaSQL, conexion);
                comando.CommandTimeout = 30;

                if (parametros != null && parametros.Count > 0)
                {
                    foreach (var parametro in parametros)
                    {
                        if (string.IsNullOrWhiteSpace(parametro.ParameterName))
                            throw new ArgumentException("Parámetro con nombre vacío encontrado");

                        if (parametro is MySqlParameter mysqlParam)
                        {
                            comando.Parameters.Add(mysqlParam);
                        }
                        else
                        {
                            comando.Parameters.Add(new MySqlParameter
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
            catch (MySqlException ex)
            {
                string mensajeError = ex.ErrorCode switch
                {
                    MySqlErrorCode.ParseError => "Error de sintaxis en la consulta SQL",
                    MySqlErrorCode.BadTable => "La tabla especificada no existe",
                    MySqlErrorCode.BadFieldError => "Columna desconocida en la consulta",
                    _ => $"Error MariaDB (Código {ex.ErrorCode}): {ex.Message}"
                };
                throw new InvalidOperationException($"Error al ejecutar la consulta en MariaDB: {mensajeError}", ex);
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
                using var conexion = new MySqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                using var comando = new MySqlCommand(consultaSql, conexion);
                comando.CommandTimeout = 5;

                if (parametros != null)
                {
                    foreach (var parametro in parametros)
                    {
                        var mp = parametro as MySqlParameter
                            ?? new MySqlParameter(parametro.ParameterName, parametro.Value ?? DBNull.Value);

                        comando.Parameters.Add(mp);
                    }
                }

                await comando.PrepareAsync();
                return (true, null);
            }
            catch (MySqlException ex)
            {
                return (false, $"Error MariaDB (Código {ex.ErrorCode}): {ex.Message}");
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
                using var conexion = new MySqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                using var comando = new MySqlCommand(nombreSP, conexion);
                comando.CommandType = CommandType.StoredProcedure;
                comando.CommandTimeout = 30;

                if (parametros != null && parametros.Count > 0)
                {
                    foreach (var parametro in parametros)
                    {
                        if (string.IsNullOrWhiteSpace(parametro.ParameterName))
                            throw new ArgumentException("Parámetro con nombre vacío encontrado");

                        var mp = parametro as MySqlParameter
                            ?? new MySqlParameter(parametro.ParameterName, parametro.Value ?? DBNull.Value);

                        comando.Parameters.Add(mp);
                    }
                }

                using var lector = await comando.ExecuteReaderAsync();
                dataTable.Load(lector);
                return dataTable;
            }
            catch (MySqlException ex)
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
                using var conexion = new MySqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                string consultaSql = @"
                    SELECT TABLE_SCHEMA
                    FROM INFORMATION_SCHEMA.TABLES
                    WHERE TABLE_NAME = @nombreTabla
                    ORDER BY 
                        CASE WHEN TABLE_SCHEMA = @esquema THEN 0 ELSE 1 END,
                        TABLE_SCHEMA
                    LIMIT 1";

                using var comando = new MySqlCommand(consultaSql, conexion);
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
                using var conexion = new MySqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                string consultaSql = @"
                    SELECT COLUMN_NAME AS Nombre,
                           DATA_TYPE AS TipoSql,
                           CHARACTER_MAXIMUM_LENGTH AS Longitud,
                           IS_NULLABLE AS Nullable,
                           COLUMN_DEFAULT AS ValorDefecto
                    FROM INFORMATION_SCHEMA.COLUMNS
                    WHERE TABLE_NAME = @nombreTabla AND TABLE_SCHEMA = @esquema
                    ORDER BY ORDINAL_POSITION";

                using var comando = new MySqlCommand(consultaSql, conexion);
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
                using var conexion = new MySqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                string consultaSql = @"
                    SELECT t.TABLE_SCHEMA AS Esquema,
                           t.TABLE_NAME AS Tabla,
                           c.COLUMN_NAME AS Columna,
                           c.DATA_TYPE AS TipoDato,
                           c.CHARACTER_MAXIMUM_LENGTH AS LongitudMaxima,
                           c.IS_NULLABLE AS Nullable,
                           c.ORDINAL_POSITION AS Posicion
                    FROM INFORMATION_SCHEMA.TABLES t
                    INNER JOIN INFORMATION_SCHEMA.COLUMNS c
                        ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME
                    WHERE t.TABLE_TYPE = 'BASE TABLE'
                    ORDER BY t.TABLE_SCHEMA, t.TABLE_NAME, c.ORDINAL_POSITION";

                using var comando = new MySqlCommand(consultaSql, conexion);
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
