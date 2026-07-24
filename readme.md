Aplicação console .NET que lê o schema de uma entidade do Dataverse, cria a tabela PostgreSQL homônima (se necessário), cria as colunas e insere os dados.

---

## Como funciona

1. Lê o `appsettings.json` para obter as configurações de conexão
2. Conecta ao Dataverse e extrai os metadados dos atributos da entidade configurada
3. Usa o `EntityName` como nome da tabela no PostgreSQL
4. Se a tabela não existir, cria com todas as colunas; se existir, adiciona colunas faltantes (`ADD COLUMN IF NOT EXISTS`)
5. Lê os registros da entidade (com paginação) e insere registro a registro na tabela

### Mapeamento de tipos

| Dataverse                         | PostgreSQL                      | Valor gravado                          |
|-----------------------------------|---------------------------------|----------------------------------------|
| Integer                           | integer                         | número                                 |
| String                            | character varying               | texto                                  |
| Memo                              | text                            | texto                                  |
| Decimal / Money                   | numeric                         | número decimal                         |
| Boolean                           | boolean                         | true/false                             |
| DateTime                          | timestamp without time zone     | data/hora                              |
| Uniqueidentifier (incl. PrimaryId)| uuid                            | GUID                                   |
| Lookup / Customer                 | uuid                            | GUID do registro relacionado           |
| Picklist / State / Status         | integer                         | valor numérico da opção                |

---

## Pré-requisitos

- .NET Framework 4.6.2
- Visual Studio 2019 ou superior
- Acesso ao ambiente Dataverse com permissão de leitura na entidade
- Acesso ao banco PostgreSQL com permissão de `CREATE`, `ALTER` e `INSERT`

---

## Como configurar

1. Copie o arquivo `appsettings.example.json` e renomeie para `appsettings.json`
2. Preencha os campos conforme o seu ambiente (veja a seção abaixo)
3. Certifique-se de que `appsettings.json` está marcado como **Copy to Output Directory: Always** no projeto (já configurado quando o arquivo existe)

### Campos do appsettings.json

**PostgreSQL**
- `ConnectionString` — string de conexão completa com o banco PostgreSQL

**Dataverse**
- `ConnectionString` — string de conexão OAuth com o ambiente Dataverse
- `EntityName` — nome lógico da entidade de origem (também usado como nome da tabela no PostgreSQL), ex: `dev_minhaentidade` ou `contact`

---

## Como compilar e executar

O repositório não inclui os binários compilados. É necessário compilar antes de executar.

**Via Visual Studio:**
1. Abra o arquivo `DataverseToPostgreSQL.sln`
2. Clique com botão direito na solução → **Restore NuGet Packages**
3. Menu **Build → Build Solution** (ou `Ctrl+Shift+B`)
4. Execute com `F5` ou `Ctrl+F5`

**Via linha de comando:**

```
nuget restore
msbuild DataverseToPostgreSQL.sln /p:Configuration=Release
bin\Release\DataverseToPostgreSQL.exe
```

> O `nuget restore` via terminal exige que o [NuGet CLI](https://www.nuget.org/downloads) esteja instalado e no PATH.

O progresso é exibido no console coluna a coluna e registro a registro. Em caso de erro em uma coluna específica, o processo continua para as demais.

---

## Observações

- A tabela e as colunas no PostgreSQL espelham os logical names do Dataverse (sem renomear)
- Se a tabela não existir, ela é criada automaticamente
- Lookups/Customer gravam apenas o GUID (sem FK no PostgreSQL)
- Picklists gravam apenas o valor numérico (sem o rótulo da opção)
- Apenas atributos customizados e o Primary Id são considerados; demais atributos de sistema são ignorados
- Tipos não mapeados são ignorados com aviso no console
- Valores nulos no Dataverse são omitidos no INSERT (a coluna fica `NULL` no PostgreSQL se não houver default)
- Colunas já existentes não são recriadas (`IF NOT EXISTS`)
- O arquivo `appsettings.json` contém credenciais — **não versione este arquivo**
- Adicione `appsettings.json` ao `.gitignore` (já incluído)

---

## Estrutura do projeto

```
DataverseToPostgreSQL/
├── AppSettings.cs
├── DataverseService.cs
├── PostgresService.cs
├── Program.cs
├── App.config
├── appsettings.example.json
├── appsettings.json              # não versionado (.gitignore)
├── packages.config
├── DataverseToPostgreSQL.csproj
├── DataverseToPostgreSQL.sln
├── Properties/
│   └── AssemblyInfo.cs
└── packages/                     # não versionado (.gitignore)
```
