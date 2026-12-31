# Catálogo e Estoque

## Responsabilidade

O serviço mantém o catálogo de serviços, o saldo dos materiais e as reservas das ordens em .NET 10/PostgreSQL, no database `mecanica_catalogo_estoque`. É proprietário do [schema e da carga inicial](sql/Init.sql), dos dados de reserva/operações/outbox, da imagem, dos manifestos Kubernetes e da fila de entrada/DLQ. BancoDados provisiona RDS/database/papéis; Infraestrutura mantém cluster, namespace, Pod Identity e ingresso.

O catálogo guarda descrição, horas e preço por hora. O estoque distingue quantidade disponível (`amount`) de reservada (`reserved_amount`). A reserva usa o UUID externo da OS como chave, sem UUID ou versão próprios. OS mantém o andamento; Pagamento emite o orçamento com base nos valores da reserva.

## Arquitetura e integrações

[Visão geral](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/0f52191e1b588bad1dd8178ad263c22d4039bada/docs/arquitetura/README.md) · [Topologia e proprietários](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/0f52191e1b588bad1dd8178ad263c22d4039bada/docs/arquitetura/topologia.md) · [Integrações HTTP/SQS](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/0f52191e1b588bad1dd8178ad263c22d4039bada/docs/arquitetura/integracoes.md)

| Integração | Contrato e autorização |
| --- | --- |
| Mecânico → catálogo/estoque | JWT `Mechanic` nas operações de `/Catalog` e `/Stock`. O ingresso AWS é listener NLB 8083 → NodePort 30083 → Pod HTTP 8080. |
| OS → reserva | Ajuste por `PUT /internal/reservations/{order_id}` e bloqueio por `POST .../lock`, com ServiceAccount de OS. |
| Pagamento/Compositor → reserva | `GET /internal/reservations/{order_id}`, com suas próprias ServiceAccounts para leitura. |
| Mensagens da Saga | Consome os sinais de OS/Pagamento e publica a confirmação ao serviço que aguarda o efeito, por SQS/outbox. |

As chamadas internas usam `https://catalogo-estoque.catalogo-estoque.svc.cluster.local:8443`, token projetado para `mecanica:catalogo-estoque` e TokenReview. A [política de autorização](src/GerenciamentoMecanicaCatalogoEstoque/Infrastructure/Authentication/WorkloadAuthorization.cs) separa escrita de OS e leitura de Pagamento/Compositor. O JWT de usuário não substitui o token de serviço. A autenticação de usuário utiliza exclusivamente o contexto do Gateway no listener HTTP/8080 protegido. O Gateway/Authorizer valida o JWT e sobrescreve os cabeçalhos reservados; HTTPS/8443 não aceita esses cabeçalhos como identidade de usuário.

### Modelo da reserva e valores de referência

O SQL mantém `catalog`, `stock`, `order_reservations`, seus itens, `order_reservation_operations` e `reservation_outbox`. [Grants do papel app](sql/GrantApplicationAccess.sql) restringem as operações usadas pelo serviço. Não há consultas diretas aos bancos dos demais proprietários.

O ajuste recebe a composição desejada e move quantidades entre disponível/reservado na mesma transação. A retirada de um item libera sua quantidade. Os itens da reserva guardam descrições, horas e valores de referência daquele diagnóstico; aumentos/reduções mantêm os valores dos itens já presentes. O bloqueio fixa a composição para a emissão do orçamento. Alterações posteriores no catálogo/estoque não reescrevem os valores já reservados.

Cada ajuste/bloqueio possui `operation_id`. Repetir a mesma operação com os mesmos dados recupera o resultado persistido, inclusive o HTTP; respostas de recusa usam `application/problem+json` e `code` estável. DELETE em catálogo/estoque inativa o cadastro e o retira das consultas operacionais. Itens inativos podem continuar em reservas existentes e não podem ser incluídos ou aumentados; referências e valores históricos são preservados.

### Papel na coreografia

A coreografia mantém cada decisão junto aos seus dados. Catálogo e Estoque confirma o efeito sobre a reserva/saldo antes de liberar o próximo participante. O processamento da mensagem, a mudança local e a confirmação de saída são persistidos na mesma transação; reentregas verificam a referência e o estado antes de repetir efeitos. [Sucesso, revisão, recusa e compensação](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/0f52191e1b588bad1dd8178ad263c22d4039bada/docs/arquitetura/saga.md).

| Sinal consumido | Efeito e confirmação publicada |
| --- | --- |
| `QuoteRejected` de Pagamento | Libera materiais e reserva, publica `ReservationReleased` para OS. |
| `QuoteChangesRequested` de Pagamento | Reabre a reserva mantendo quantidades reservadas, publica `ReservationReopened` para OS. |
| `CompensateQuote` de Pagamento | Confere o bloqueio e a conciliação; publica `ReservationCompensated` para OS, com `REOPENED` ou `ABSENT` conforme o resultado confirmado. |
| `RepairCompleted` de OS | Consome os materiais e conclui a reserva, publica `ReservationCompleted` para Pagamento iniciar a cobrança. |

Na compensação, um bloqueio correspondente retorna a `EDITABLE`, preservando os itens/saldo reservado. `ABSENT` só é confirmado depois de conciliar o saldo com as reservas ativas; divergências de bloqueio/saldo seguem tentativas e DLQ. OS aguarda a confirmação antes de retornar ao diagnóstico. A cobrança aguarda `ReservationCompleted`; a conclusão técnica de OS por si só não confirma o consumo.

O publicador tenta até cinco vezes com o mesmo `message_id`, em intervalos de 1, 2, 4 e 8 segundos após falhas. Ao esgotar, mantém `FAILED`/`last_error`. O consumidor confirma a mensagem depois da transação ou de reconhecer repetição/etapa superada; dependência pendente ou mensagem inválida segue visibilidade/redrive. [Schemas/exemplos SQS v1](contracts/sqs/README.md) · [Guia operacional](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/0f52191e1b588bad1dd8178ad263c22d4039bada/operations/saga-recovery.md).

## Como executar localmente

Pré-requisitos: SDK .NET 10, PostgreSQL e `psql` no PATH. PostgreSQL 16.15 é a referência do RDS/Testcontainers. Docker Linux é necessário para a suíte completa de outbox/SQS. Os exemplos abaixo são PowerShell na raiz deste repositório.

### Inicializar um database vazio

Em uma instância local descartável, com os nomes ainda disponíveis, conecte como administrador:

```powershell
$env:PGHOST = '127.0.0.1'
$env:PGPORT = '5432' # Ajuste à porta local.
psql -X --username postgres --dbname postgres --set=ON_ERROR_STOP=1
```

No console `psql`, crie os papéis/database. As senhas são exemplos exclusivos do ensaio local:

```sql
CREATE ROLE mecanica_catalogo_estoque_init LOGIN PASSWORD 'catalogo-init-local';
CREATE ROLE mecanica_catalogo_estoque_app LOGIN PASSWORD 'catalogo-app-local';
CREATE DATABASE mecanica_catalogo_estoque OWNER mecanica_catalogo_estoque_init;
\q
```

Aplique schema, seeds e grants em uma transação:

```powershell
$env:PGUSER = 'mecanica_catalogo_estoque_init'
$env:PGPASSWORD = 'catalogo-init-local'
psql -X --set=ON_ERROR_STOP=1 --single-transaction --dbname=mecanica_catalogo_estoque --file=sql/Init.sql --file=sql/GrantApplicationAccess.sql
if ($LASTEXITCODE -ne 0) { throw 'Falha ao inicializar o database vazio.' }
$env:PGUSER = 'mecanica_catalogo_estoque_app'
$env:PGPASSWORD = 'catalogo-app-local'
psql -X --set=ON_ERROR_STOP=1 --dbname=mecanica_catalogo_estoque --file=sql/VerifyReadiness.sql
if ($LASTEXITCODE -ne 0) { throw 'Papel app sem acesso ao schema.' }
Remove-Item Env:PGPASSWORD
```

`Init.sql` é uma carga para banco vazio, não uma migração reaplicável. Os seeds incluem o serviço `8dcc551f-5c3a-4746-8f51-a18be6107a2f` (Troca de Óleo, uma hora, R$ 20/h) e o material `b03ae302-a3dc-40ba-a7ce-2430a7f0ee5d` (Óleo de motor/Lubrax, R$ 10,99, dez disponíveis e zero reservados).

### Configurar e iniciar o host

```powershell
$env:ConnectionStrings__DefaultConnection = "Host=127.0.0.1;Port=$env:PGPORT;Database=mecanica_catalogo_estoque;Username=mecanica_catalogo_estoque_app;Password=catalogo-app-local;SSL Mode=Disable"
$env:Inbox__Enabled = 'false'
$env:Outbox__Enabled = 'false'
Remove-Item Env:Runtime__DatabaseSecretId,Env:Runtime__JwtSecretId -ErrorAction SilentlyContinue
dotnet restore GerenciamentoMecanicaCatalogoEstoque.slnx
dotnet run --project src/GerenciamentoMecanicaCatalogoEstoque --no-launch-profile -- --urls http://127.0.0.1:8080
```

Esse ensaio fornece banco e contexto sintético do Gateway em loopback e mantém os workers desligados para a consulta HTTP. `SSL Mode=Disable` se limita ao banco local; em RDS o processo valida CA e hostname. Em AWS, `Runtime__DatabaseSecretId` aponta somente para a credencial de aplicação do proprietário, lida por Pod Identity; o runtime não lê o Secret JWT.

### Conferir probes, catálogo e estoque

Em outro terminal, as três probes devem retornar HTTP 200 e `Healthy`. Startup/live verificam processo; ready consulta as tabelas de catálogo, saldo, reservas, operações e outbox com o papel app.

```powershell
Invoke-RestMethod http://127.0.0.1:8080/health/startup
Invoke-RestMethod http://127.0.0.1:8080/health/live
Invoke-RestMethod http://127.0.0.1:8080/health/ready
# Contexto sintetico do Gateway: somente neste host isolado em loopback.
$localHeaders = @{ 'X-Mecanica-User-Id'='d6221a66-8114-4d0b-b088-397b8d0d5393'; 'X-Mecanica-User-Role'='Mechanic' }
Invoke-RestMethod 'http://127.0.0.1:8080/Catalog?id=8dcc551f-5c3a-4746-8f51-a18be6107a2f' -Headers $localHeaders | Select-Object id,description,hours,pricePerHour
Invoke-RestMethod 'http://127.0.0.1:8080/Stock?id=b03ae302-a3dc-40ba-a7ce-2430a7f0ee5d' -Headers $localHeaders | Select-Object id,name,brand,price,amount,reservedAmount
```

Esperado: HTTP 200 e uma lista com cada UUID/valor do seed. Sem o contexto do Gateway, `/Catalog` retorna 401. Os cabeçalhos simulam o Gateway somente em loopback. Em Hom/Prd, o cliente envia o JWT ao Gateway; o Authorizer o valida e fornece o contexto sobrescrito. A consulta a reservas internas continua exigindo ServiceAccount/TokenReview em HTTPS/8443; cabeçalhos de usuário não substituem essa identidade. Encerre o host com `Ctrl+C`.

### SQS local, URLs e credenciais

[Guia central da Saga](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/0f52191e1b588bad1dd8178ad263c22d4039bada/local/saga/README.md). Com Docker Linux iniciado, na raiz de **Infraestrutura**:

```powershell
python local/saga/sqs.py up --include-email --smoke
```

Na raiz de **Catálogo e Estoque**:

```powershell
$env:SAGA_SQS_TEST_MANIFEST = (Resolve-Path ../GerenciamentoMecanicaInfraestrutura/.aws-emulator/saga/endpoints.json).Path
$sagaLocalProfile = Get-Content -Raw $env:SAGA_SQS_TEST_MANIFEST | ConvertFrom-Json
$sagaLocalProfile.endpoint
$sagaLocalProfile.queues.'catalogo-estoque'.queue_url
$sagaLocalProfile.routes.ReservationReleased
$sagaLocalProfile.routes.ReservationReopened
$sagaLocalProfile.routes.ReservationCompensated
$sagaLocalProfile.routes.ReservationCompleted
dotnet test GerenciamentoMecanicaCatalogoEstoque.slnx -c Release --filter TestCategory=AwsEmulator --logger 'trx;LogFileName=catalogo-sqs.trx' --results-directory artifacts/test-results/sqs
```

O endpoint é `https://127.0.0.1:9297`, região `us-east-1`, conta local `000000000000`. O manifesto informa URLs/ARNs em `queues`/`routes`, `credentials_file`, `config_file` e `ca_bundle` temporários. [SagaInboxTransport](tests/GerenciamentoMecanicaCatalogoEstoque.Tests/SagaInboxTransport.cs) e [OutboxPublisherTests](tests/GerenciamentoMecanicaCatalogoEstoque.Tests/OutboxPublisherTests.cs) constroem o cliente local com essas credenciais e a CA, exercitando componentes reais de consumo/publicação. Preserve a validação TLS e mantenha os arquivos temporários fora do Git/relatórios.

`SAGA_SQS_TEST_MANIFEST` é lido pelas suítes. O host usa o cliente AWS SDK/cadeia de credenciais e não configura automaticamente endpoint/CA a partir desse arquivo. Apenas habilitar os workers e definir a variável de teste não liga o host ao emulador. O percurso suportado por este guia é a integração dos componentes pelas suítes; um host avulso com endpoint/CA local não foi validado nesta rodada.

| Worker do host em AWS | Configuração |
| --- | --- |
| Consumidor | `Inbox__Enabled=true`, `Inbox__Region`, `Inbox__QueueName`. |
| Publicador | `Outbox__Enabled=true`, `Outbox__Region` e `Outbox__QueueNames__ReservationReleased`, `ReservationReopened`, `ReservationCompensated`, `ReservationCompleted`; as quatro rotas são obrigatórias. |

Inbox/Outbox usam a mesma região. O runtime resolve URLs por `GetQueueUrl`. A entrada/DLQ do consumidor pertencem ao [Terraform deste serviço](terraform/sqs.tf), com prefixo `mecanica-<ambiente>-catalogo-estoque-inbox`, cinco recebimentos, visibilidade de 60 segundos e retenção de quatro/14 dias para entrada/DLQ. No emulador, o prefixo é `mecanica-local-`.

Execute as suítes sem outros consumidores disputando filas. Ao terminar, execute `python local/saga/sqs.py down` na raiz de Infraestrutura e remova `SAGA_SQS_TEST_MANIFEST` da sessão. Recriar o perfil descarta filas e troca credenciais/CA.

## Contratos da API

| Operações | Finalidade e sucesso |
| --- | --- |
| `POST/GET /Catalog`, `PATCH/DELETE /Catalog/{id}` | Registrar/listar/alterar/inativar serviço; perfil Mechanic. Consulta aceita `id`/`description`. |
| `POST/GET /Stock`, `DELETE /Stock/{id}` | Registrar/listar/inativar material; perfil Mechanic. Consulta aceita `id`/`name`/`brand`. |
| `POST/PATCH /Stock/amount/{id}` | Adicionar/remover quantidade, com controle do disponível. |
| `PATCH /Stock/price/{id}` | Alterar preço de referência do material. |
| `GET /internal/reservations/{order_id}` | Ler a reserva como Pagamento/Compositor. |
| `PUT /internal/reservations/{order_id}` e `POST .../lock` | Ajustar/bloquear como OS, com `operation_id` e composição. |

[OpenAPI interno de reservas](contracts/http/v1/reservations.openapi.yaml) detalha os payloads, os resultados idempotentes e os códigos de negócio. [Contratos SQS](contracts/sqs/README.md) mantêm schemas/exemplos das confirmações por tipo e `schema_version`.

O contrato público é gerado do código por [PublicOpenApi.cs](src/GerenciamentoMecanicaCatalogoEstoque/PublicOpenApi.cs), excluindo `/internal/*` e `/health/*` e declarando Bearer. Para gerar localmente, com o host encerrado e as configurações locais disponíveis:

```powershell
$catalogStockOpenApi = Join-Path (Get-Location) 'artifacts/openapi/catalogo-estoque'
dotnet build src/GerenciamentoMecanicaCatalogoEstoque/GerenciamentoMecanicaCatalogoEstoque.csproj -c Release -p:OpenApiGenerateDocuments=true "-p:OpenApiDocumentsDirectory=$catalogStockOpenApi"
```

Saída: `openapi.json` nesse diretório, OpenAPI 3.0. A CI empacota `openapi-<sha>` e a release deve preservar o contrato da revisão entregue. Postman central e Swagger estático ainda dependem das REQ-11-09/REQ-11-10; os links serão adicionados quando publicados.

## Build e deploy

[Dockerfile](Dockerfile) · [Deployment](deploy/kubernetes/base/deployment.yaml) · [Services/ServiceAccount/configuração](deploy/kubernetes/base) · [Hom](deploy/kubernetes/overlays/hom) · [Prd](deploy/kubernetes/overlays/prd)

```powershell
dotnet build GerenciamentoMecanicaCatalogoEstoque.slnx -c Release
docker build -t mecanica/catalogo-estoque:local .
kubectl kustomize deploy/kubernetes/overlays/hom
kubectl kustomize deploy/kubernetes/overlays/prd
```

| Workflow | Função |
| --- | --- |
| [CI](.github/workflows/ci.yml) | PRs para develop/main: build, testes/cobertura, SonarQube Cloud, manifestos, Dockerfile e OpenAPI, usando reutilizável fixado em SHA e `saga_sqs: true`. |
| [Deploy](.github/workflows/deploy.yml) | Manual por ambiente ou push quando `DEPLOY_AUTO_HOM`/`DEPLOY_AUTO_PRD` está habilitado. Seleciona CI/revisão aprovada, publica/reutiliza imagem por digest, inicializa schema e verifica rollout. |
| [Destroy](.github/workflows/destroy.yml) | Manual, fases `workload`/`resources`: aplicação e depois filas/DLQ, respeitando dependências. [Procedimento](deploy/DESTROY.md). |

`develop → hom`, `main → prd`. Namespace/Deployment/ServiceAccount `catalogo-estoque`, imagem `mecanica/catalogo-estoque`. `AWS_ROLE_ARN`/`AWS_REGION` pertencem ao Environment; OIDC autentica a pipeline e Pod Identity o runtime. O processo lê somente `/mecanica/<ambiente>/database/catalogo-estoque` na inicialização; não lê chave JWT. A imagem inclui a CA regional do RDS para validar certificado/hostname.

O Job de deploy aplica `Init.sql` e `GrantApplicationAccess.sql` da revisão do serviço e executa [VerifyReadiness.sql](sql/VerifyReadiness.sql) com o papel app antes do rollout. Mantenha a consulta coerente com a readiness do processo. Cada ambiente é recriado vazio; não há reaplicação de schema divergente como migração automática.

A base cria namespace, TLS/políticas, associação Pod Identity e NLB/listener/target group; este repositório aplica seus Services e Deployment. API, consumidor e publicador executam no mesmo processo. A fase de workload não provisiona automaticamente o Terraform das filas: elas devem estar preparadas pelo proprietário antes de habilitar o consumo. O descarte do workload preserva o namespace da base; os dados só saem depois dos consumidores ausentes.

## Testes e evidências

### Suíte completa e alternativa local

Com Docker Linux e o perfil SQS/manifesto preparados para os casos aplicáveis:

```powershell
dotnet test GerenciamentoMecanicaCatalogoEstoque.slnx -c Release --logger trx --results-directory artifacts/test-results
```

`CatalogStockTests` aceita `CATALOG_STOCK_TEST_DB_CONNECTION` (database vazio/init) e `CATALOG_STOCK_TEST_APP_DB_CONNECTION` (papel app). `OutboxPublisherTests` cria seu próprio PostgreSQL 16.15 via Testcontainers, mesmo com essas variáveis. Os casos `AwsEmulator` dependem do manifesto. A suíte completa requer Docker; testes ignorados não comprovam SQS.

Para uma seleção local sem Docker, crie outro database vazio com os papéis já preparados, sem instalar schema nele:

```powershell
psql -X --username postgres --dbname postgres --set=ON_ERROR_STOP=1 --command 'CREATE DATABASE catalog_stock_tests OWNER mecanica_catalogo_estoque_init;'
if ($LASTEXITCODE -ne 0) { throw 'Falha ao criar database vazio para os testes.' }
$env:CATALOG_STOCK_TEST_DB_CONNECTION = "Host=127.0.0.1;Port=$env:PGPORT;Database=catalog_stock_tests;Username=mecanica_catalogo_estoque_init;Password=catalogo-init-local"
$env:CATALOG_STOCK_TEST_APP_DB_CONNECTION = "Host=127.0.0.1;Port=$env:PGPORT;Database=catalog_stock_tests;Username=mecanica_catalogo_estoque_app;Password=catalogo-app-local"
dotnet test GerenciamentoMecanicaCatalogoEstoque.slnx -c Release --filter 'FullyQualifiedName!~OutboxPublisherTests&TestCategory!=AwsEmulator' --logger 'trx;LogFileName=catalogo-local.trx' --results-directory artifacts/test-results/catalogo-local
```

A fixture instala schema/grants. Uma nova execução precisa de outro database vazio; remova as duas variáveis da sessão para voltar ao Testcontainers. O filtro exclui explicitamente a classe de outbox e a categoria SQS e não substitui a suíte completa. A rodada inicial com PostgreSQL 18.3 teve duas divergências de SQLSTATE; a revalidação completa com Docker/PostgreSQL 16.15 e SQS local aprovou todos os casos, sem alterar as asserções. Use a versão de referência para reproduzir o aceite; consulte o registro abaixo.

### Cobertura e recuperação

O mínimo é **80% das linhas de produção** de `GerenciamentoMecanicaCatalogoEstoque.dll`. [coverage.config.xml](coverage.config.xml) exclui testes/dependências e código marcado como gerado. Com `dotnet-coverage` disponível e as dependências da suíte completa preparadas:

```powershell
dotnet build GerenciamentoMecanicaCatalogoEstoque.slnx -c Release
dotnet-coverage collect "dotnet test GerenciamentoMecanicaCatalogoEstoque.slnx -c Release --no-build --no-restore --logger trx --results-directory artifacts/test-results" --settings coverage.config.xml --output artifacts/coverage/CatalogoEstoque.cobertura.xml --output-format cobertura
```

Relatório parcial ou coleta com testes falhos não comprova o aceite de cobertura da entrega. Para retomar um registro `FAILED`, com a conexão do papel app configurada, reagende o mesmo UUID:

```powershell
$messageId = 'UUID-DA-MENSAGEM-FAILED'
dotnet run --project src/GerenciamentoMecanicaCatalogoEstoque --no-launch-profile -- --resume-outbox $messageId
```

Em AWS, o comando carrega somente o Secret de banco, sem exigir JWT. O publicador mantém o identificador nas retentativas; redrive/compensação seguem o guia operacional, sem criar nova mensagem para disfarçar uma pendência.

### Evidência local e versão entregue

[Registro da verificação da REQ-11-04](docs/evidencias/req-11-04-verificacao-local.md) identifica a seleção executada, falhas, versões, probes/consultas e contrato gerado. Artefatos completos locais em `artifacts/req-11-04/`, ignorados pelo Git.

A revalidação completa, sem filtro de testes, aprovou **110 testes, zero falhos e zero ignorados**, com **83,36% de cobertura** (1.267/1.520 linhas). Inclui outbox e consumo/publicação no SQS local; os relatórios estão separados da seleção inicial em `artifacts/req-11-04/docker-20261215/`.

| Evidência da entrega | Estado |
| --- | --- |
| Release/tag/commit integrado | Release definitiva pendente. A revisão implantada em Hom está identificada abaixo. |
| Testes/cobertura preservados | [Relatório da CI em Hom](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/50669459590/artifacts/17384005023) conferido. Preservação na release definitiva pendente. |
| OpenAPI da release | [Contratos da revisão testada](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/50669459590/artifacts/17382609214) conferidos, com SHA-256 igual ao da definição de Hom. Vínculo à release definitiva pendente. |
| Deploy em Hom | Deploy e rollout de [Catálogo e Estoque](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/50827210066/attempts/1) confirmados em Hom. SHA e digest detalhados abaixo. |
| Integração SQS | Componentes reais de consumo/publicação aprovados nas suítes locais e no [BDD integrado em Hom](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/actions/runs/50944499614). Host avulso com CA do emulador permanece fora da validação. |
| Postman e Swagger centrais | [Coleção nativa e lock do candidato](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/tree/0f52191e1b588bad1dd8178ad263c22d4039bada/postman) e [Swagger público](https://pknfelps.github.io/GerenciamentoMecanicaInfraestrutura/) disponíveis. Candidato fase4-2026-12-27-rc1 com 43 operações; o aceite integrado anterior e as revisões de Hom abaixo permanecem históricos. Vínculo à release final pendente. |

### Evidências da revisão implantada em Hom (21/12/2026)

Revisão integrada [`690f8de3b24b9b06afe0aaf029980a97ae2dcdbf`](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/commit/690f8de3b24b9b06afe0aaf029980a97ae2dcdbf) e revisão testada `626667519b61ec975f00b46861cd2a2b0923bbc0`. A [CI do PR #15](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/50669459590/attempts/1) foi aprovada com Quality Gate, build, testes, manifestos e publicação do OpenAPI. Os registros originais de deploy correspondem aos SHAs e digests dos workloads conferidos em Hom em 22/12/2026.

| Componente | Testes aprovados | Cobertura de linhas |
| --- | ---: | ---: |
| Catálogo e Estoque | 137, zero falhos/ignorados | 1588/1850 (85,84%) |

- [Artefato de testes e cobertura](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/50669459590/artifacts/17384005023), SHA-256 do ZIP `569ac4454d9733c235a122bd5fab9601ef80c10ffb9f70199e76a2aca1acc731`.
- [Artefato OpenAPI](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/50669459590/artifacts/17382609214), SHA-256 do ZIP `e078ee76da6a70e84e778f72fc8d792bbd0546df685922a01194efa4ed6153fd`. Os documentos OpenAPI 3.0.4 correspondem aos hashes e às rotas avaliadas pelo Gateway.
  - Catálogo e Estoque: 10 operações, SHA-256 `f97e5b4dd5f90eb9a06f13c65180a9e02463fe536a0d750ff00b8d301fe8ef56`.
- Catálogo e Estoque: [registro do deploy](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/50827210066/artifacts/17449053769), imagem `sha256:6927dcd981669f7b6c930b8ae943435a80a09196b1aa0a647bd2062854a76108`, rollout verificado e réplica atual pronta (1/1).

Os artefatos de CI estavam disponíveis na conferência, com retenção até 20/03/2027. Os hashes foram conferidos e as cópias foram preservadas localmente. A vinculação à release definitiva e a preservação nela permanecem pendentes. O Gateway avaliado segue no mesmo deployment.

O [modelo/checklist comuns](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/0f52191e1b588bad1dd8178ad263c22d4039bada/docs/documentacao/README.md) orienta a conferência. Links de Infraestrutura fixam uma revisão publicada, conferida na auditoria documental da REQ-11-11. A tarefa permanece em revisão enquanto faltarem os aceites e os vínculos da versão entregue.

### Pacote de cobertura conferido — REQ-06-08

SHA efetivamente testado pela CI: `b040e9a2a33a1b69b1eda39003c6f79c4bec3e06`. Candidato conferido nesta preparação: `dee870045e8a3967501b6056c390ef0c1c6e0868`. São revisões distintas: a comparação Git confirmou igualdade de todos os arquivos de produção, testes, projetos/dependências, filtros e demais entradas rastreadas, com exceção dos caminhos explicitamente fora da coleta listados no manifesto. As diferenças atuais são somente o pin de deploy/validação de acesso da REQ-09-02 e sua documentação; não foi alegada igualdade da árvore Git inteira.

| Componente | Testes aprovados | Linhas Cobertura | Cobertura |
| --- | ---: | ---: | ---: |
| Catálogo e Estoque | 179 | 1645/1885 | 87.27% |

[Relatórios/proveniência](docs/evidencias/req-06-08-cobertura-atual.md) · [Manifesto](docs/evidencias/req-06-08-cobertura-atual.json) · [Artefato original da CI](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/52307240524/artifacts/18054362832). ZIP local `coverage-catalogo-estoque-b040e9a2a33a1b69b1eda39003c6f79c4bec3e06.zip`, SHA-256 `4356ea0a76cbc1e0a6120717ccca2e9c5fda5f73d8ce04ae832088ce8f92beeb`; anexo na release e URL definitiva pendentes. Validação desta rodada é local sobre relatórios preservados, sem nova execução de testes da aplicação, CI, deploy ou Hom.

### Coleta local histórica — REQ-06-08 (27/12/2026)

Coleta local completa em 27/12/2026 no SHA `e50ff085977d1bd65961605f87ad8446deba0277`, antes desta alteração documental. SDK 10.0.402, dotnet-coverage 18.8.0 e Docker local; sem filtro de testes, sem falhas ou ignorados. Não é evidência de uma nova execução de CI ou deploy de Hom.

| Componente | Testes aprovados | Linhas cobertas / executáveis | Cobertura |
| --- | ---: | ---: | ---: |
| Catálogo e Estoque | 156 | 1650/1913 | 86.25% |

[Relatório e reprodução](docs/evidencias/req-06-08-cobertura-local.md) · [Manifesto do pacote](docs/evidencias/req-06-08-cobertura-local.json). Pacote de revisão `coverage-catalogo-estoque-e50ff085977d1bd65961605f87ad8446deba0277.zip`, SHA-256 `70d8fbe5f91b0823cda3b46c1a7cdc6c32d313c135c4f6523bfc1e79e14360be`. Publicação/anexo na release correspondente e o link definitivo continuam pendentes.

## Instrumentação dos fluxos HTTP

Verificação local da REQ-10-02: **121 testes completos aprovados, zero falhos/ignorados; 84,91% de cobertura**.

O [guia de observabilidade](docs/observabilidade.md) descreve identidade, configuração OTLP, propagação W3C, sanitização, testes completos e o aceite integrado da próxima subida de Hom. [Evidência da REQ-10-02](docs/evidencias/req-10-02.md).

A REQ-10-03 persiste o contexto W3C junto da outbox e o publica como atributo SQS, preservando-o nas retentativas e na retomada. Cada tentativa tem seu próprio span: [contrato e reprodução](docs/observabilidade.md#contexto-durável-e-publicação-sqs--req-10-03) e [resultados completos/capturas locais](docs/evidencias/req-10-03.md). A correlação do consumo está descrita na seção da REQ-10-04 abaixo; o aceite integrado permanece na próxima subida de Hom.


### Sinais de falha, retentativa e compensação

A REQ-10-07 acrescenta resultados operacionais com dimensões fechadas e correlação em logs/traces. Consulte o [contrato dos sinais](docs/observabilidade-falhas.md) e as [evidências locais](docs/evidencias/req-10-07.md). O Collector de e-mail está configurado somente para Hom, conforme autorização do usuário; Prd permanece sem a nova ativação e permissões. Ingestão real continua dependente da próxima subida de Hom, sem deploy nesta tarefa.

### Correlação do consumo SQS — REQ-10-04

Cada mensagem processada gera um span Consumer em Mecanica.Inbox, com nome fixo sqs process. O worker solicita somente o atributo traceparent e usa o contexto W3C válido como pai. Contexto ausente ou inválido inicia um trace novo, isolado da atividade ambiente do polling. O retorno do handler e a confirmação no SQS continuam determinando ACK e retentativa.

O span preserva messaging.message.id com o UUID técnico do SQS, message_id com o identificador do envelope, order_id e o resultado acknowledged/retry/failed/cancelled. Identificadores entram em logs/traces. Baggage, tracestate, atributos livres, conteúdo da mensagem e detalhes de exceção são sanitizados na exportação. As métricas conservam suas dimensões fechadas.

As regressões cobrem o PollOnceAsync, o contexto válido/ausente/inválido, falha no ACK, retentativa, restauração do contexto ambiente e sanitização. A suíte completa usa o perfil SQS local e as dependências Docker documentadas acima. O aceite de correlação no New Relic real permanece para o próximo provisionamento de Hom.


### Vínculos da documentação — REQ-11-11

Na conferência de 27/12/2026, as referências comuns foram corrigidas para um commit publicado de Infraestrutura; o commit anterior retornava 404 no GitHub. A coleção nativa já está integrada e o Swagger público apresenta o candidato fase4-2026-12-27-rc1. A mudança é somente documental, sem novo build/teste/deploy da aplicação. Os relatórios e digests históricos acima continuam associados às revisões efetivamente testadas/implantadas; não comprovam um rollout do código atual. Releases e aceites da versão final permanecem pendentes. [Checklist e auditoria](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/0f52191e1b588bad1dd8178ad263c22d4039bada/docs/documentacao/checklist-artefatos.md).

## Validação manual do isolamento de deploy

O workflow existente oferece `operation: validate-access` para conferir a role real no namespace próprio e a negação nos demais, usando dry-run no servidor. Somente disparo manual em `develop/hom`; o padrão continua `deploy`. [Preparação, ordem de integração e aceite pendente em Hom](docs/evidencias/req-09-02-workflows.md).

## Gates de prontidão da subida

Os contratos da REQ-09-12 distinguem base, dados, aplicações e entrada pública e bloqueiam o avanço diante de dependência incompleta ou de outra revisão. [Alterações deste proprietário, integração e aceite em Hom](docs/evidencias/req-09-12-prontidao.md).

## Coordenação do ciclo de ambiente

A [preparação da REQ-08-10](docs/evidencias/req-08-10-coordenacao.md) integra as entradas proprietárias ao coordenador com revisão congelada e trava global. O aceite integrado fica para o próximo ciclo autorizado de Hom.

## Autenticação por contexto do Gateway — REQ-03-22

O runtime aceita um UUID e um papel reconhecido, únicos, somente no listener HTTP/8080. O ingresso desse listener é restrito ao NLB privado. HTTPS/8443 mantém ServiceAccount/TokenReview e rejeita contexto de usuário. Não há validação local ou leitura do segredo de assinatura JWT nos microsserviços. [Contrato, limites e validações locais](docs/evidencias/req-03-22-contexto-gateway.md). O aceite real depende do próximo deploy autorizado de Hom.

### Anexos do ciclo de entrega — REQ-08-12

[Deploy/CI, SHAs, digests e anexos preparados](docs/evidencias/req-08-12-ciclo-entrega.md) · [Manifesto e publicação pendente](docs/evidencias/req-08-12-ciclo-entrega.json). Evidências históricas de Hom preservadas; links definitivos de release serão preenchidos após autorização/publicação.
