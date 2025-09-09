// RepositorioConsultasSqlServer.cs — Implementación específica para ejecutar consultas SQL parametrizadas en SQL Server
// Ubicación: Repositorios/RepositorioConsultasSqlServer.cs
//
// Principios SOLID aplicados:
// - SRP: Esta clase solo se encarga de ejecutar consultas SQL parametrizadas en SQL Server
// - DIP: Implementa IRepositorioConsultas e usa IProveedorConexion
// - OCP: Si se necesita PostgreSQL, se crea otra implementación sin tocar esta
// - LSP: Es intercambiable con cualquier otra implementación de IRepositorioConsultas

using System;                                          // Para excepciones y tipos básicos
using System.Collections.Generic;                      // Para List<>
using System.Threading.Tasks;                          // Para async/await
using System.Data;                                     // Para DataTable
using System.Data.Common;                              // Para DbParameter
using Microsoft.Data.SqlClient;                        // Para SqlConnection, SqlCommand, SqlParameter
using webapicsharp.Repositorios.Abstracciones;         // Para IRepositorioConsultas
using webapicsharp.Servicios.Abstracciones;            // Para IProveedorConexion

namespace webapicsharp.Repositorios
{
    /// <summary> /// Implementación específica para ejecutar consultas SQL parametrizadas en SQL Server. /// 
    /// /// Esta clase encapsula toda la lógica específica de SQL Server para consultas arbitrarias: 
    /// /// - Conexión usando SqlConnection y SqlCommand /// - Manejo de parámetros SQL específicos de SQL Server 
    /// /// - Conversión de tipos SQL Server a tipos .NET /// - Manejo de excepciones SqlException específicas
    ///  /// - Optimizaciones de rendimiento para SQL Server /// /// Diferencias con RepositorioLecturaSqlServer: 
    /// /// - RepositorioLecturaSqlServer: SELECT * FROM tabla (consultas estándar) 
    /// /// - RepositorioConsultasSqlServer: Consultas SQL arbitrarias (JOINs, agregaciones, etc.) /// 
    /// /// Reutiliza infraestructura existente pero especializada en consultas complejas. /// </summary>
    public class RepositorioConsultasSqlServer : IRepositorioConsultas
    {
        // Campo privado que mantiene referencia al proveedor de conexión // 
        // Aplica DIP: depende de abstracción, no de implementación concreta
        private readonly IProveedorConexion _proveedorConexion;
        // Campo privado que mantiene referencia al proveedor de conexión // 
        // Aplica DIP: depende de abstracción, no de implementación concreta

        public RepositorioConsultasSqlServer(IProveedorConexion proveedorConexion)
        {
            _proveedorConexion = proveedorConexion ?? throw new ArgumentNullException(
                nameof(proveedorConexion),
                "IProveedorConexion no puede ser null. Verificar registro en Program.cs."
            );
        }
        /// <summary> /// Implementa IRepositorioConsultas.EjecutarConsultaParametrizadaAsync para SQL Server. /// 
        /// /// Proceso específico para SQL Server: ///
        ///  1. Validar parámetros de entrada ///
        ///  2. Obtener cadena de conexión via IProveedorConexion ///
        ///  3. Crear conexión SqlConnection específica de SQL Server ///
        ///  4. Preparar SqlCommand con la consulta y parámetros ///
        ///  5. Ejecutar consulta de forma asíncrona ///
        ///  6. Cargar resultados en DataTable manteniendo esquema ///
        ///  7. Manejar errores específicos de SQL Server ///
        ///  8. Liberar recursos automáticamente con using ///
        ///  </summary> ///
        ///  <param name="consultaSQL">Consulta SQL a ejecutar</param> 
        /// /// <param name="parametros">Parámetros SQL para la consulta</param> ///
        ///  <returns>DataTable con resultados</returns>

        public async Task<DataTable> EjecutarConsultaParametrizadaAsync(
            string consultaSQL,
            List<DbParameter>? parametros
        )
        {
            // FASE 1: VALIDACIONES DE ENTRADA
            if (string.IsNullOrWhiteSpace(consultaSQL))
                throw new ArgumentException("La consulta SQL no puede estar vacía.", nameof(consultaSQL));
            // FASE 2: PREPARACIÓN DE ESTRUCTURA DE DATOS
            var dataTable = new DataTable();
            try
            {
                // FASE 3: OBTENCIÓN DE CONEXIÓN (APLICANDO DIP) //
                //  Usa la infraestructura existente sin duplicar configuración
                string cadenaConexion = _proveedorConexion.ObtenerCadenaConexion();
                // FASE 4: CONEXIÓN A SQL SERVER // 
                // Usar 'using' garantiza liberación de recursos incluso si hay excepción
                using var conexion = new SqlConnection(cadenaConexion);
                await conexion.OpenAsync();
                // FASE 5: PREPARACIÓN DEL COMANDO SQL
                using var comando = new SqlCommand(consultaSQL, conexion);
                // Configurar timeout para consultas complejas
                comando.CommandTimeout = 30; // 30 segundos, ajustable según necesidades
                // FASE 6: AGREGAR PARÁMETROS DE FORMA SEGURA
                if (parametros != null && parametros.Count > 0)
                {
                    foreach (var parametro in parametros)
                    {
                        // Validar nombre de parámetro
                        if (parametro is SqlParameter sqlParam)
                        {
                            var parametroClonado = new SqlParameter
                            {
                                ParameterName = sqlParam.ParameterName,
                                Value = sqlParam.Value ?? DBNull.Value,
                                SqlDbType = sqlParam.SqlDbType,
                                Size = sqlParam.Size,
                                Precision = sqlParam.Precision,
                                Scale = sqlParam.Scale
                            };
                            comando.Parameters.Add(parametroClonado);
                        }
                        else
                        {
                            throw new ArgumentException($"El parámetro {parametro.ParameterName} no es un SqlParameter válido para SQL Server.");
                        }
                    }
                }

                using var lector = await comando.ExecuteReaderAsync();
                dataTable.Load(lector);

                return dataTable;
            }
            catch (SqlException sqlEx)
            {
                string mensajeError = sqlEx.Number switch
                {
                    2 => "Timeout: La consulta tardó demasiado en ejecutarse",
                    207 => "Nombre de columna inválido en la consulta SQL",
                    208 => "Tabla o vista especificada no existe en la base de datos",
                    102 => "Error de sintaxis en la consulta SQL",
                    515 => "Valor null no permitido en columna que no acepta nulls",
                    547 => "Violación de restricción de clave foránea",
                    2812 => "Procedimiento almacenado no encontrado",
                    _ => $"Error SQL Server (Código {sqlEx.Number}): {sqlEx.Message}"
                };

                throw new InvalidOperationException($"Error al ejecutar consulta SQL: {mensajeError}", sqlEx);
            }
        }

        public async Task<(bool esValida, string? mensajeError)> ValidarConsultaAsync(
            string consultaSQL,
            List<DbParameter>? parametros
        )
        {
            if (string.IsNullOrWhiteSpace(consultaSQL))
                return (false, "La consulta no puede estar vacía");

            try
            {
                string cadenaConexion = _proveedorConexion.ObtenerCadenaConexion();

                using var conexion = new SqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                using var comandoParseOnly = new SqlCommand("SET PARSEONLY ON", conexion);
                await comandoParseOnly.ExecuteNonQueryAsync();

                using var comandoValidacion = new SqlCommand(consultaSQL, conexion);

                if (parametros != null)
                {
                    foreach (var parametro in parametros)
                    {
                        if (parametro is SqlParameter sqlParam)
                        {
                            comandoValidacion.Parameters.Add(new SqlParameter
                            {
                                ParameterName = sqlParam.ParameterName,
                                SqlDbType = sqlParam.SqlDbType,
                                Value = DBNull.Value
                            });
                        }
                    }
                }

                await comandoValidacion.ExecuteNonQueryAsync();

                using var comandoParseOff = new SqlCommand("SET PARSEONLY OFF", conexion);
                await comandoParseOff.ExecuteNonQueryAsync();

                return (true, null);
            }
            catch (SqlException sqlEx)
            {
                string mensajeError = sqlEx.Number switch
                {
                    102 => "Error de sintaxis SQL",
                    207 => "Nombre de columna inválido",
                    208 => "Objeto no válido (tabla/vista no existe)",
                    _ => $"Error de validación: {sqlEx.Message}"
                };

                return (false, mensajeError);
            }
            catch (Exception ex)
            {
                return (false, $"Error inesperado en validación: {ex.Message}");
            }
        }

        public async Task<DataTable> EjecutarProcedimientoAlmacenadoAsync(
            string nombreSP,
            List<DbParameter>? parametros
        )
        {
            if (string.IsNullOrWhiteSpace(nombreSP))
                throw new ArgumentException("El nombre del procedimiento almacenado no puede estar vacío.", nameof(nombreSP));

            var dataTable = new DataTable();

            try
            {
                string cadenaConexion = _proveedorConexion.ObtenerCadenaConexion();

                using var conexion = new SqlConnection(cadenaConexion);
                await conexion.OpenAsync();

                using var comando = new SqlCommand(nombreSP, conexion);
                comando.CommandType = CommandType.StoredProcedure;
                comando.CommandTimeout = 30;

                if (parametros != null && parametros.Count > 0)
                {
                    foreach (var parametro in parametros)
                    {
                        if (parametro is SqlParameter sqlParam)
                        {
                            var parametroClonado = new SqlParameter
                            {
                                ParameterName = sqlParam.ParameterName,
                                Value = sqlParam.Value ?? DBNull.Value,
                                SqlDbType = sqlParam.SqlDbType,
                                Size = sqlParam.Size,
                                Precision = sqlParam.Precision,
                                Scale = sqlParam.Scale
                            };
                            comando.Parameters.Add(parametroClonado);
                        }
                        else
                        {
                            throw new ArgumentException($"El parámetro {parametro.ParameterName} no es un SqlParameter válido para SQL Server.");
                        }
                    }
                }

                using var lector = await comando.ExecuteReaderAsync();
                dataTable.Load(lector);

                return dataTable;
            }
            catch (SqlException sqlEx)
            {
                string mensajeError = sqlEx.Number switch
                {
                    2812 => "Procedimiento almacenado no encontrado",
                    201 => "Error en parámetros del procedimiento almacenado",
                    2 => "Timeout: El procedimiento tardó demasiado en ejecutarse",
                    _ => $"Error SQL Server en procedimiento almacenado (Código {sqlEx.Number}): {sqlEx.Message}"
                };

                throw new InvalidOperationException(
                    $"Error al ejecutar procedimiento almacenado '{nombreSP}': {mensajeError}", sqlEx
                );
            }
        }

        public async Task<string?> ObtenerEsquemaTablaAsync(string nombreTabla, string esquemaPredeterminado)
        {
            string cadenaConexion = _proveedorConexion.ObtenerCadenaConexion();

            using var conexion = new SqlConnection(cadenaConexion);
            await conexion.OpenAsync();

            string consultaSql = @"
                SELECT TOP 1 TABLE_SCHEMA 
                FROM INFORMATION_SCHEMA.TABLES 
                WHERE TABLE_NAME = @nombreTabla 
                ORDER BY 
                    CASE WHEN TABLE_SCHEMA = @esquema THEN 0 ELSE 1 END, 
                    TABLE_SCHEMA";

            using var comando = new SqlCommand(consultaSql, conexion);
            comando.Parameters.Add(new SqlParameter("@nombreTabla", nombreTabla));
            comando.Parameters.Add(new SqlParameter("@esquema", esquemaPredeterminado));

            var resultado = await comando.ExecuteScalarAsync();
            return resultado?.ToString();
        }

        public async Task<DataTable> ObtenerEstructuraTablaAsync(string nombreTabla, string esquema)
        {
            var dataTable = new DataTable();
            string cadenaConexion = _proveedorConexion.ObtenerCadenaConexion();

            using var conexion = new SqlConnection(cadenaConexion);
            await conexion.OpenAsync();

            string consultaSql = @"
                SELECT c.COLUMN_NAME AS Nombre, c.DATA_TYPE AS TipoSql, c.CHARACTER_MAXIMUM_LENGTH AS Longitud,
                       c.IS_NULLABLE AS Nullable, c.COLUMN_DEFAULT AS ValorDefecto,
                       COLUMNPROPERTY(OBJECT_ID(QUOTENAME(c.TABLE_SCHEMA) + '.' + QUOTENAME(c.TABLE_NAME)), c.COLUMN_NAME, 'IsIdentity') AS EsIdentidad,
                       CASE WHEN pk.COLUMN_NAME IS NOT NULL THEN 1 ELSE 0 END AS EsPrimaria
                FROM INFORMATION_SCHEMA.COLUMNS c
                LEFT JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE pk
                    ON pk.TABLE_SCHEMA = c.TABLE_SCHEMA AND pk.TABLE_NAME = c.TABLE_NAME
                    AND pk.COLUMN_NAME = c.COLUMN_NAME
                    AND OBJECTPROPERTY(OBJECT_ID(pk.CONSTRAINT_NAME), 'IsPrimaryKey') = 1
                WHERE c.TABLE_NAME = @nombreTabla AND c.TABLE_SCHEMA = @esquema
                ORDER BY c.ORDINAL_POSITION";

            using var comando = new SqlCommand(consultaSql, conexion);
            comando.Parameters.Add(new SqlParameter("@nombreTabla", nombreTabla));
            comando.Parameters.Add(new SqlParameter("@esquema", esquema));

            using var lector = await comando.ExecuteReaderAsync();
            dataTable.Load(lector);

            return dataTable;
        }

        public async Task<DataTable> ObtenerEstructuraBaseDatosAsync(string? nombreBD)
        {
            var dataTable = new DataTable();
            string cadenaConexion = _proveedorConexion.ObtenerCadenaConexion();

            using var conexion = new SqlConnection(cadenaConexion);
            await conexion.OpenAsync();

            string consultaSql = @"
                SELECT 
                    t.TABLE_SCHEMA AS Esquema,
                    t.TABLE_NAME AS Tabla,
                    c.COLUMN_NAME AS Columna,
                    c.DATA_TYPE AS TipoDato,
                    c.CHARACTER_MAXIMUM_LENGTH AS LongitudMaxima,
                    c.IS_NULLABLE AS Nullable,
                    CASE WHEN COLUMNPROPERTY(OBJECT_ID(t.TABLE_SCHEMA + '.' + t.TABLE_NAME), c.COLUMN_NAME, 'IsIdentity') = 1 THEN 'SI' ELSE 'NO' END AS Identidad,
                    c.ORDINAL_POSITION AS Posicion
                FROM INFORMATION_SCHEMA.TABLES t
                INNER JOIN INFORMATION_SCHEMA.COLUMNS c
                    ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME
                WHERE t.TABLE_TYPE = 'BASE TABLE'
                ORDER BY t.TABLE_SCHEMA, t.TABLE_NAME, c.ORDINAL_POSITION";

            using var comando = new SqlCommand(consultaSql, conexion);

            using var lector = await comando.ExecuteReaderAsync();
            dataTable.Load(lector);

            return dataTable;
        }
    }
}
