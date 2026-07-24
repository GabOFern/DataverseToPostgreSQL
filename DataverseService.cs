using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;

namespace DataverseToPostgreSQL
{
    public class DataverseService
    {
        private readonly ServiceClient _serviceClient;
        private const int PageSize = 5000;

        public DataverseService(string connectionString)
        {
            _serviceClient = new ServiceClient(connectionString);

            if (!_serviceClient.IsReady)
                throw new Exception("Falha na conexão com o Dataverse: " + _serviceClient.LastError);

            Console.WriteLine("Conexão com o Dataverse estabelecida com sucesso!");
        }

        public List<(string LogicalName, AttributeTypeCode AttributeType, int? MaxLength)> GetEntitySchema(string entityName)
        {
            var schema = new List<(string, AttributeTypeCode, int?)>();

            try
            {
                var response = (RetrieveEntityResponse)_serviceClient.Execute(new RetrieveEntityRequest
                {
                    LogicalName = entityName,
                    EntityFilters = EntityFilters.Attributes,
                    RetrieveAsIfPublished = true
                });

                foreach (var attribute in response.EntityMetadata.Attributes)
                {
                    if (!IsExportableAttribute(attribute))
                        continue;

                    if (!attribute.AttributeType.HasValue)
                        continue;

                    var attributeType = attribute.AttributeType.Value;

                    if (!IsSupportedType(attributeType))
                    {
                        Console.WriteLine($"[Aviso] Tipo não suportado: {attributeType} para o atributo {attribute.LogicalName}");
                        continue;
                    }

                    int? maxLength = null;
                    if (attribute is StringAttributeMetadata stringAttr)
                        maxLength = stringAttr.MaxLength;

                    schema.Add((attribute.LogicalName, attributeType, maxLength));
                }
            }
            catch (FaultException<OrganizationServiceFault> ex)
            {
                LogDataverseError("obter esquema da entidade", entityName, ex);
            }
            catch (Exception ex)
            {
                LogGeneralError("obter esquema da entidade", entityName, ex);
            }

            return schema;
        }

        public IEnumerable<Entity> GetEntityRecords(string entityName, IEnumerable<string> columnNames)
        {
            var columns = columnNames.Distinct().ToArray();
            if (columns.Length == 0)
                yield break;

            var query = new QueryExpression(entityName)
            {
                ColumnSet = new ColumnSet(columns),
                PageInfo = new PagingInfo
                {
                    Count = PageSize,
                    PageNumber = 1,
                    PagingCookie = null
                }
            };

            while (true)
            {
                EntityCollection results;
                try
                {
                    results = _serviceClient.RetrieveMultiple(query);
                }
                catch (FaultException<OrganizationServiceFault> ex)
                {
                    LogDataverseError("ler registros", entityName, ex);
                    yield break;
                }
                catch (Exception ex)
                {
                    LogGeneralError("ler registros", entityName, ex);
                    yield break;
                }

                foreach (var entity in results.Entities)
                    yield return entity;

                if (!results.MoreRecords)
                    break;

                query.PageInfo.PageNumber++;
                query.PageInfo.PagingCookie = results.PagingCookie;
            }
        }

        private static bool IsExportableAttribute(AttributeMetadata attribute)
        {
            if (attribute == null || string.IsNullOrEmpty(attribute.LogicalName))
                return false;

            if (!string.IsNullOrEmpty(attribute.AttributeOf))
                return false;

            if (attribute.IsValidForRead == false)
                return false;

            if (attribute.AttributeType == AttributeTypeCode.Virtual)
                return false;

            // Inclui atributos customizados e o id da entidade (PrimaryKey / Uniqueidentifier)
            if (attribute.IsCustomAttribute == true)
                return true;

            if (attribute.IsPrimaryId == true)
                return true;

            return false;
        }

        private static bool IsSupportedType(AttributeTypeCode attributeType)
        {
            switch (attributeType)
            {
                case AttributeTypeCode.Integer:
                case AttributeTypeCode.String:
                case AttributeTypeCode.Memo:
                case AttributeTypeCode.Decimal:
                case AttributeTypeCode.Money:
                case AttributeTypeCode.Boolean:
                case AttributeTypeCode.DateTime:
                case AttributeTypeCode.Uniqueidentifier:
                case AttributeTypeCode.Lookup:
                case AttributeTypeCode.Customer:
                case AttributeTypeCode.Picklist:
                case AttributeTypeCode.State:
                case AttributeTypeCode.Status:
                    return true;
                default:
                    return false;
            }
        }

        private void LogDataverseError(string acao, string contexto, FaultException<OrganizationServiceFault> ex)
        {
            Console.WriteLine($"[Erro Dataverse] Falha ao {acao} em '{contexto}':");
            Console.WriteLine($"Mensagem: {ex.Message}");
            Console.WriteLine($"Detalhes: {ex.Detail?.Message}");
            Console.WriteLine($"Código de Erro: {ex.Detail?.ErrorCode}");
            Console.WriteLine($"Stack Trace: {ex.StackTrace}");
            if (ex.InnerException != null)
                Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
        }

        private void LogGeneralError(string acao, string contexto, Exception ex)
        {
            Console.WriteLine($"[Erro Geral] Falha ao {acao} em '{contexto}':");
            Console.WriteLine($"Mensagem: {ex.Message}");
            Console.WriteLine($"Stack Trace: {ex.StackTrace}");
            if (ex.InnerException != null)
                Console.WriteLine($"Exceção Interna: {ex.InnerException.Message}");
        }
    }
}
