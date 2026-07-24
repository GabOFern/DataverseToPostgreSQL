using Npgsql;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DataverseToPostgreSQL
{
    public class PostgresService
    {
        private readonly string _connectionString;
        private static readonly Regex SafeIdentifierRegex = new Regex(@"^[a-zA-Z_][a-zA-Z0-9_]*$", RegexOptions.Compiled);

        public PostgresService(string connectionString)
        {
            _connectionString = connectionString;
        }

        public List<(string AttributeLogicalName, string ColumnName)> CreateColumnsFromSchema(
            string tableName,
            List<(string LogicalName, string PostgresType)> schema)
        {
            var fieldMapping = new List<(string AttributeLogicalName, string ColumnName)>();
            var validColumns = new List<(string LogicalName, string PostgresType)>();

            foreach (var column in schema)
            {
                if (!SafeIdentifierRegex.IsMatch(column.LogicalName))
                {
                    Console.WriteLine($"[Aviso] Nome de coluna inválido: '{column.LogicalName}'. Ignorando.");
                    continue;
                }

                validColumns.Add(column);
            }

            if (validColumns.Count == 0)
                return fieldMapping;

            try
            {
                using (var conn = new NpgsqlConnection(_connectionString))
                {
                    conn.Open();
                    Console.WriteLine("Conexão com o PostgreSQL estabelecida com sucesso!");

                    if (!TableExists(conn, tableName))
                    {
                        Console.WriteLine($"[Table] Criando tabela '{tableName}'...");
                        CreateTable(conn, tableName, validColumns);
                        Console.WriteLine($"[Table] Tabela '{tableName}' criada com {validColumns.Count} coluna(s).");

                        foreach (var column in validColumns)
                            fieldMapping.Add((column.LogicalName, column.LogicalName));
                    }
                    else
                    {
                        Console.WriteLine($"[Table] Tabela '{tableName}' já existe.");

                        foreach (var column in validColumns)
                        {
                            Console.WriteLine($"[Column] Criando/verificando '{column.LogicalName}' ({column.PostgresType})...");

                            string sql = $"ALTER TABLE {QuoteIdent(tableName)} ADD COLUMN IF NOT EXISTS {QuoteIdent(column.LogicalName)} {column.PostgresType};";

                            try
                            {
                                using (var cmd = new NpgsqlCommand(sql, conn))
                                {
                                    cmd.ExecuteNonQuery();
                                }

                                Console.WriteLine($"[Column] '{column.LogicalName}' pronto.");
                                fieldMapping.Add((column.LogicalName, column.LogicalName));
                            }
                            catch (NpgsqlException ex)
                            {
                                Console.WriteLine($"[Erro PostgreSQL] Falha ao criar coluna '{column.LogicalName}': {ex.Message}");
                                if (ex.InnerException != null)
                                    Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
                            }
                        }
                    }
                }
            }
            catch (NpgsqlException ex)
            {
                Console.WriteLine($"[Erro PostgreSQL] Falha ao criar tabela/colunas '{tableName}':");
                Console.WriteLine($"Mensagem: {ex.Message}");
                if (ex.InnerException != null)
                    Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Erro Geral] Falha ao criar tabela/colunas '{tableName}':");
                Console.WriteLine($"Mensagem: {ex.Message}");
                Console.WriteLine($"Stack Trace: {ex.StackTrace}");
                if (ex.InnerException != null)
                    Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
            }

            return fieldMapping;
        }

        public void InsertRecord(string tableName, Dictionary<string, object> values)
        {
            if (values == null || values.Count == 0)
                return;

            var columns = values.Keys.ToList();
            var columnList = string.Join(", ", columns.Select(QuoteIdent));
            var paramList = string.Join(", ", columns.Select((c, i) => "@p" + i));

            string sql = $"INSERT INTO {QuoteIdent(tableName)} ({columnList}) VALUES ({paramList});";

            using (var conn = new NpgsqlConnection(_connectionString))
            {
                conn.Open();
                using (var cmd = new NpgsqlCommand(sql, conn))
                {
                    for (int i = 0; i < columns.Count; i++)
                    {
                        object value = values[columns[i]] ?? DBNull.Value;
                        cmd.Parameters.AddWithValue("@p" + i, value);
                    }

                    cmd.ExecuteNonQuery();
                }
            }
        }

        private static bool TableExists(NpgsqlConnection conn, string tableName)
        {
            ParseTableName(tableName, out string schemaName, out string bareTableName);

            const string sql = @"
                SELECT 1
                FROM information_schema.tables
                WHERE table_schema = @schema
                  AND table_name = @table
                LIMIT 1;";

            using (var cmd = new NpgsqlCommand(sql, conn))
            {
                cmd.Parameters.AddWithValue("@schema", schemaName);
                cmd.Parameters.AddWithValue("@table", bareTableName);
                return cmd.ExecuteScalar() != null;
            }
        }

        private static void CreateTable(
            NpgsqlConnection conn,
            string tableName,
            List<(string LogicalName, string PostgresType)> columns)
        {
            var definitions = columns.Select(c => $"{QuoteIdent(c.LogicalName)} {c.PostgresType}");
            string sql = $"CREATE TABLE {QuoteIdent(tableName)} ({string.Join(", ", definitions)});";

            using (var cmd = new NpgsqlCommand(sql, conn))
            {
                cmd.ExecuteNonQuery();
            }
        }

        private static void ParseTableName(string tableName, out string schemaName, out string bareTableName)
        {
            if (string.IsNullOrWhiteSpace(tableName))
                throw new ArgumentException("Nome de tabela inválido.", nameof(tableName));

            if (tableName.Contains("."))
            {
                var parts = tableName.Split('.');
                if (parts.Length != 2)
                    throw new ArgumentException($"Nome de tabela inválido: '{tableName}'.", nameof(tableName));

                schemaName = parts[0];
                bareTableName = parts[1];
            }
            else
            {
                schemaName = "public";
                bareTableName = tableName;
            }
        }

        private static string QuoteIdent(string identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier))
                throw new ArgumentException("Identificador PostgreSQL inválido.", nameof(identifier));

            // Suporta schema.tabela (ex: public.minha_tabela)
            if (identifier.Contains("."))
            {
                var parts = identifier.Split('.');
                foreach (var part in parts)
                {
                    if (!SafeIdentifierRegex.IsMatch(part))
                        throw new ArgumentException($"Identificador PostgreSQL inválido: '{part}'.", nameof(identifier));
                }

                return string.Join(".", parts.Select(p => "\"" + p.Replace("\"", "\"\"") + "\""));
            }

            if (!SafeIdentifierRegex.IsMatch(identifier))
                throw new ArgumentException($"Identificador PostgreSQL inválido: '{identifier}'.", nameof(identifier));

            return "\"" + identifier.Replace("\"", "\"\"") + "\"";
        }
    }
}
