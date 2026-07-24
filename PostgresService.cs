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
            List<(string LogicalName, string PostgresType)> schema,
            string fieldPrefix)
        {
            var fieldMapping = new List<(string AttributeLogicalName, string ColumnName)>();

            try
            {
                using (var conn = new NpgsqlConnection(_connectionString))
                {
                    conn.Open();
                    Console.WriteLine("Conexão com o PostgreSQL estabelecida com sucesso!");

                    foreach (var column in schema)
                    {
                        string columnName = ToColumnName(column.LogicalName, fieldPrefix);

                        if (!SafeIdentifierRegex.IsMatch(columnName))
                        {
                            Console.WriteLine($"[Aviso] Nome de coluna inválido gerado a partir de '{column.LogicalName}': '{columnName}'. Ignorando.");
                            continue;
                        }

                        Console.WriteLine($"[Column] Criando/verificando '{columnName}' ({column.PostgresType})...");

                        string sql = $"ALTER TABLE {QuoteIdent(tableName)} ADD COLUMN IF NOT EXISTS {QuoteIdent(columnName)} {column.PostgresType};";

                        try
                        {
                            using (var cmd = new NpgsqlCommand(sql, conn))
                            {
                                cmd.ExecuteNonQuery();
                            }

                            Console.WriteLine($"[Column] '{columnName}' pronto.");
                            fieldMapping.Add((column.LogicalName, columnName));
                        }
                        catch (NpgsqlException ex)
                        {
                            Console.WriteLine($"[Erro PostgreSQL] Falha ao criar coluna '{columnName}': {ex.Message}");
                            if (ex.InnerException != null)
                                Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
                        }
                    }
                }
            }
            catch (NpgsqlException ex)
            {
                Console.WriteLine($"[Erro PostgreSQL] Falha ao criar colunas na tabela '{tableName}':");
                Console.WriteLine($"Mensagem: {ex.Message}");
                if (ex.InnerException != null)
                    Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Erro Geral] Falha ao criar colunas na tabela '{tableName}':");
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

        public static string ToColumnName(string logicalName, string fieldPrefix)
        {
            if (string.IsNullOrEmpty(logicalName))
                return logicalName;

            if (!string.IsNullOrEmpty(fieldPrefix) &&
                logicalName.StartsWith(fieldPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return logicalName.Substring(fieldPrefix.Length);
            }

            return logicalName;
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
