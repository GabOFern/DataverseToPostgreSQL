using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;
using Newtonsoft.Json;
using Npgsql;
using System;
using System.Collections.Generic;
using System.IO;
using System.ServiceModel;

namespace DataverseToPostgreSQL
{
    class Program
    {
        static void Main(string[] args)
        {
            try
            {
                string configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.json");
                if (!File.Exists(configPath))
                {
                    Console.WriteLine($"Arquivo de configuração não encontrado: {configPath}");
                    Console.WriteLine("Copie appsettings.example.json para appsettings.json e preencha os valores.");
                    return;
                }

                AppSettings settings = JsonConvert.DeserializeObject<AppSettings>(File.ReadAllText(configPath));

                Console.WriteLine("Iniciando o processo de criação de colunas no PostgreSQL...");
                Console.WriteLine("Conectando ao Dataverse...");

                var dataverseService = new DataverseService(settings.Dataverse.ConnectionString);
                var schema = dataverseService.GetEntitySchema(settings.Dataverse.EntityName);

                if (schema.Count == 0)
                {
                    Console.WriteLine($"Nenhum atributo exportável encontrado na entidade '{settings.Dataverse.EntityName}'.");
                    return;
                }

                var postgresSchema = new List<(string LogicalName, string PostgresType)>();
                foreach (var attr in schema)
                {
                    string postgresType = MapToPostgresType(attr.AttributeType, attr.MaxLength);
                    if (postgresType == null)
                    {
                        Console.WriteLine($"[Aviso] Tipo não suportado para coluna: {attr.AttributeType} ({attr.LogicalName})");
                        continue;
                    }

                    postgresSchema.Add((attr.LogicalName, postgresType));
                }

                string tableName = settings.Dataverse.EntityName;
                Console.WriteLine($"Tabela PostgreSQL de destino: '{tableName}'");

                var postgresService = new PostgresService(settings.PostgreSQL.ConnectionString);
                var fieldMapping = postgresService.CreateColumnsFromSchema(tableName, postgresSchema);

                if (fieldMapping.Count == 0)
                {
                    Console.WriteLine("Nenhuma coluna foi criada/mapeada. Abortando inserção de dados.");
                    return;
                }

                Console.WriteLine("Colunas criadas/verificadas com sucesso!");
                Console.WriteLine("Iniciando inserção de dados no PostgreSQL...");
                InsertData(dataverseService, postgresService, settings, schema, fieldMapping);
                Console.WriteLine("Dados inseridos no PostgreSQL com sucesso!");
            }
            catch (FaultException<OrganizationServiceFault> ex)
            {
                Console.WriteLine($"[Erro Fatal Dataverse] {ex.Message}");
                Console.WriteLine($"Detalhes: {ex.Detail?.Message}");
                Console.WriteLine($"Código: {ex.Detail?.ErrorCode}");
                if (ex.InnerException != null)
                    Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Erro Fatal] {ex.Message}");
                Console.WriteLine($"Stack Trace: {ex.StackTrace}");
                if (ex.InnerException != null)
                    Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
            }
            finally
            {
                Console.WriteLine("Pressione qualquer tecla para sair...");
                Console.ReadKey();
            }
        }

        static void InsertData(
            DataverseService dataverseService,
            PostgresService postgresService,
            AppSettings settings,
            List<(string LogicalName, AttributeTypeCode AttributeType, int? MaxLength)> schema,
            List<(string AttributeLogicalName, string ColumnName)> fieldMapping)
        {
            var schemaDict = new Dictionary<string, AttributeTypeCode>(StringComparer.OrdinalIgnoreCase);
            foreach (var col in schema)
                schemaDict[col.LogicalName] = col.AttributeType;

            var attributeNames = new List<string>();
            foreach (var mapping in fieldMapping)
                attributeNames.Add(mapping.AttributeLogicalName);

            try
            {
                int count = 0;
                foreach (var record in dataverseService.GetEntityRecords(settings.Dataverse.EntityName, attributeNames))
                {
                    var values = new Dictionary<string, object>();

                    foreach (var mapping in fieldMapping)
                    {
                        if (!record.Contains(mapping.AttributeLogicalName) || record[mapping.AttributeLogicalName] == null)
                            continue;

                        if (!schemaDict.TryGetValue(mapping.AttributeLogicalName, out AttributeTypeCode attributeType))
                        {
                            Console.WriteLine($"[Aviso] Tipo não encontrado para '{mapping.AttributeLogicalName}'. Ignorando.");
                            continue;
                        }

                        object rawValue = record[mapping.AttributeLogicalName];
                        object converted = ConvertValue(rawValue, attributeType, mapping.AttributeLogicalName);
                        if (converted != null)
                            values[mapping.ColumnName] = converted;
                    }

                    if (values.Count == 0)
                    {
                        Console.WriteLine("[Aviso] Registro sem valores mapeados. Ignorando.");
                        continue;
                    }

                    postgresService.InsertRecord(settings.Dataverse.EntityName, values);
                    count++;
                    Console.WriteLine($"[Insert] Registro inserido. Total: {count}");
                }
            }
            catch (FaultException<OrganizationServiceFault> ex)
            {
                Console.WriteLine($"[Erro Dataverse] Falha ao ler dados: {ex.Message}");
                Console.WriteLine($"Detalhes: {ex.Detail?.Message}");
                if (ex.InnerException != null)
                    Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
            }
            catch (NpgsqlException ex)
            {
                Console.WriteLine($"[Erro PostgreSQL] Falha ao inserir dados: {ex.Message}");
                if (ex.InnerException != null)
                    Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Erro Geral] Falha ao inserir dados: {ex.Message}");
                Console.WriteLine($"Stack Trace: {ex.StackTrace}");
                if (ex.InnerException != null)
                    Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
            }
        }

        static string MapToPostgresType(AttributeTypeCode attributeType, int? maxLength)
        {
            switch (attributeType)
            {
                case AttributeTypeCode.Integer:
                    return "integer";
                case AttributeTypeCode.String:
                    int length = maxLength.HasValue && maxLength.Value > 0 ? maxLength.Value : 100;
                    if (length > 10485760)
                        length = 10485760;
                    return $"character varying({length})";
                case AttributeTypeCode.Memo:
                    return "text";
                case AttributeTypeCode.Decimal:
                case AttributeTypeCode.Money:
                    return "numeric";
                case AttributeTypeCode.Boolean:
                    return "boolean";
                case AttributeTypeCode.DateTime:
                    return "timestamp without time zone";
                case AttributeTypeCode.Uniqueidentifier:
                case AttributeTypeCode.Lookup:
                case AttributeTypeCode.Customer:
                    return "uuid";
                case AttributeTypeCode.Picklist:
                case AttributeTypeCode.State:
                case AttributeTypeCode.Status:
                    return "integer";
                default:
                    return null;
            }
        }

        static object ConvertValue(object rawValue, AttributeTypeCode attributeType, string attributeName)
        {
            try
            {
                switch (attributeType)
                {
                    case AttributeTypeCode.Integer:
                        return Convert.ToInt32(rawValue);
                    case AttributeTypeCode.String:
                    case AttributeTypeCode.Memo:
                        return rawValue.ToString();
                    case AttributeTypeCode.Decimal:
                        return Convert.ToDecimal(rawValue);
                    case AttributeTypeCode.Money:
                        if (rawValue is Money money)
                            return money.Value;
                        return Convert.ToDecimal(rawValue);
                    case AttributeTypeCode.Boolean:
                        return Convert.ToBoolean(rawValue);
                    case AttributeTypeCode.DateTime:
                        return Convert.ToDateTime(rawValue);
                    case AttributeTypeCode.Uniqueidentifier:
                        if (rawValue is Guid guid)
                            return guid;
                        return Guid.Parse(rawValue.ToString());
                    case AttributeTypeCode.Lookup:
                    case AttributeTypeCode.Customer:
                        if (rawValue is EntityReference entityRef)
                            return entityRef.Id;
                        if (rawValue is Guid lookupGuid)
                            return lookupGuid;
                        return Guid.Parse(rawValue.ToString());
                    case AttributeTypeCode.Picklist:
                    case AttributeTypeCode.State:
                    case AttributeTypeCode.Status:
                        if (rawValue is OptionSetValue optionSet)
                            return optionSet.Value;
                        return Convert.ToInt32(rawValue);
                    default:
                        Console.WriteLine($"[Aviso] Tipo não suportado para inserção: {attributeType} ({attributeName})");
                        return null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Aviso] Falha ao converter '{attributeName}' ({attributeType}): {ex.Message}");
                return null;
            }
        }
    }
}
