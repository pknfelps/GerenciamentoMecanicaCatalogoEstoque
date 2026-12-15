# Catálogo e Estoque

Serviço ASP.NET Core do sistema de gerenciamento da mecânica. Mantém o catálogo de serviços, o estoque de materiais e as reservas das ordens de serviço em seu próprio database PostgreSQL.

## Topologia e propriedade

[Visão geral da arquitetura](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/db2161810222b800d02b17382695a87affbfb2b2/docs/arquitetura/README.md) · [Topologia e propriedade](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/db2161810222b800d02b17382695a87affbfb2b2/docs/arquitetura/topologia.md) · [Integrações HTTP/SQS](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/db2161810222b800d02b17382695a87affbfb2b2/docs/arquitetura/integracoes.md) · [Guia de SQS local e resultados](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/db2161810222b800d02b17382695a87affbfb2b2/local/saga/README.md).

Este repositório mantém o workload de `catalogo-estoque`, schema/carga e outbox em `mecanica_catalogo_estoque`, além da entrada SQS e DLQ. BancoDados provisiona RDS/database/papéis; Infraestrutura mantém cluster, namespace, Pod Identity e ingresso. O serviço aplica seu schema pelo Job do próprio deploy.

## Participação na Saga

Catálogo e Estoque aplica a transação de reserva antes de confirmar seu resultado. Publica `ReservationReleased` na recusa, `ReservationReopened` no pedido de alteração, `ReservationCompleted` no consumo e `ReservationCompensated` na recuperação de uma emissão encerrada.

[Coreografia e diagramas](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/db2161810222b800d02b17382695a87affbfb2b2/docs/arquitetura/saga.md) · [Contratos SQS](contracts/sqs/README.md) · [Perfil local da Saga](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/db2161810222b800d02b17382695a87affbfb2b2/local/saga/README.md)

## Execução local

1. Em um database vazio com os papéis provisionados, aplique o esquema, a carga educacional e os grants na mesma transação.

   ~~~bash
   psql -X --set=ON_ERROR_STOP=on --single-transaction --dbname=mecanica_catalogo_estoque \
     --username=mecanica_catalogo_estoque_init --file=sql/Init.sql --file=sql/GrantApplicationAccess.sql
   ~~~

   Para desenvolvimento com um único usuário local, aplique `sql/Init.sql` na transação como proprietário do database.

2. Configure `ConnectionStrings__DefaultConnection` com o papel `mecanica_catalogo_estoque_app` e `Jwt__Issuer`, `Jwt__Audience` e `Jwt__Key` com os valores do ambiente. O serviço valida os tokens HS256 da AuthFunction nas rotas operacionais nesta etapa.
3. Execute `dotnet run --project src/GerenciamentoMecanicaCatalogoEstoque` com o SDK .NET 10. Use `/health/startup` para confirmar que a configuração inicial foi carregada e `/health/live` para verificar o processo. A rota `/health/ready` confere o acesso às tabelas de catálogo, saldo, reservas e outbox no PostgreSQL.

O workflow de deploy usa os SQLs deste repositório, na mesma revisão da aplicação, para rodar o Job PostgreSQL antes do rollout. O Job aplica `sql/Init.sql` e `sql/GrantApplicationAccess.sql` com o papel de inicialização e executa `sql/VerifyReadiness.sql` com o papel de aplicação. Ao alterar a consulta de readiness da aplicação, atualize a verificação SQL junto.

As operações de `/Catalog` e `/Stock` usam o perfil `Mechanic` e preservam as rotas e formatos da API. As operações `DELETE` inativam os cadastros e os removem das consultas operacionais. Itens inativos podem permanecer em reservas existentes e ficam indisponíveis para inclusões e aumentos.

## Imagem e Kubernetes

~~~bash
docker build -t mecanica/catalogo-estoque:local .
kubectl kustomize deploy/kubernetes/overlays/hom
kubectl kustomize deploy/kubernetes/overlays/prd
~~~

Os overlays usam o namespace e o ServiceAccount `catalogo-estoque`. O deploy substitui `pending` pelo digest publicado em `mecanica/catalogo-estoque`. A API HTTP, o consumidor SQS e o publicador da outbox executam no mesmo Deployment. O ConfigMap define o nome da fila de entrada e os destinos de publicação por ambiente.

A aplicação lê os Secrets `/mecanica/<ambiente>/database/catalogo-estoque` e `/mecanica/<ambiente>/base/jwt` via Pod Identity. A imagem usa a CA regional do RDS para validar o certificado e o hostname do PostgreSQL. O comando `--resume-outbox` carrega somente a credencial de banco.

## Reservas

A interface de aplicação `IReservations` permite consultar, ajustar, bloquear, reabrir, liberar e consumir a reserva. O identificador externo `order_id` é a chave da reserva. Cada ajuste recebe a composição desejada de serviços e materiais. Remover um item da composição libera sua quantidade de material. O estoque guarda a quantidade disponível em `amount` e a reservada em `reserved_amount`.

Os itens guardam quantidades e valores de referência daquele diagnóstico. Aumentos ou reduções de quantidade mantêm os valores dos itens já presentes. O estoque aplica as movimentações e grava o resultado da operação na mesma transação. A repetição da mesma operação com os mesmos dados devolve o resultado gravado.

O [contrato OpenAPI interno](contracts/http/v1/reservations.openapi.yaml) descreve ajuste, bloqueio e leitura da reserva. OS usa sua ServiceAccount para ajustar e bloquear. Pagamento e Compositor consultam com as próprias ServiceAccounts. Cada token tem a audiência `mecanica:catalogo-estoque`.

Uma repetição do ajuste ou bloqueio com o mesmo `operation_id` e a mesma composição recupera o resultado original, inclusive o status HTTP. As recusas de negócio usam `application/problem+json` com o campo estável `code`.

## Testes

Execute `dotnet test` na raiz do repositório. Por padrão, a suíte usa Docker para subir um PostgreSQL 16.15 descartável. Para usar PostgreSQL local, aponte `CATALOG_STOCK_TEST_DB_CONNECTION` para a conexão de inicialização de um database **vazio e descartável**. Defina também `CATALOG_STOCK_TEST_APP_DB_CONNECTION` para exercitar o papel de aplicação provisionado nesse database.

### Cobertura de linhas

Com o `dotnet-coverage` disponível e as dependências locais dos testes acima em execução, rode na raiz:

```sh
dotnet build GerenciamentoMecanicaCatalogoEstoque.slnx -c Release
dotnet-coverage collect "dotnet test GerenciamentoMecanicaCatalogoEstoque.slnx -c Release --no-build --no-restore" --settings coverage.config.xml --output artifacts/coverage/CatalogoEstoque.cobertura.xml --output-format cobertura
```

O relatório Cobertura conta as linhas executáveis e cobertas do assembly `GerenciamentoMecanicaCatalogoEstoque`.
O filtro exclui assemblies de teste e dependências externas. O código marcado como gerado também fica fora da medição.

Para incluir os testes do SQS na coleta, defina `SAGA_SQS_TEST_MANIFEST` conforme a seção [Publicador da outbox](#publicador-da-outbox).

## Publicador da outbox

Ative o publicador com `Outbox__Enabled=true`, configure `Outbox__Region` e informe os nomes das filas em `Outbox__QueueNames__ReservationReleased`, `Outbox__QueueNames__ReservationReopened`, `Outbox__QueueNames__ReservationCompleted` e `Outbox__QueueNames__ReservationCompensated`. O processo usa as credenciais AWS do workload.

O publicador confirma cada registro após a resposta do SQS. As cinco tentativas usam o mesmo `message_id`, com intervalos de um, dois, quatro e oito segundos após falhas. Ao esgotar as tentativas, o registro guarda o motivo em `last_error` e fica em `FAILED`.

Com a conexão do papel de aplicação configurada, retome um registro `FAILED` por UUID. O comando reagenda o mesmo registro para o publicador.

~~~bash
dotnet run --project src/GerenciamentoMecanicaCatalogoEstoque --no-launch-profile -- --resume-outbox <message-id>
~~~

Os testes de integração com AWS Emulator usam `SAGA_SQS_TEST_MANIFEST` com o caminho do `endpoints.json` gerado pelo perfil local da Saga em Infraestrutura.

## Consumidor SQS

Ative o consumidor com `Inbox__Enabled=true`, `Inbox__Region` e `Inbox__QueueName`, usando o nome da fila de entrada deste serviço. Quando os dois processos estiverem ativos, configure a mesma região para `Inbox` e `Outbox`.

Em `CompensateQuote`, o bloqueio correspondente volta a `EDITABLE` e mantém os itens e o saldo reservado. A confirmação `ReservationCompensated` informa `REOPENED` ou, se a reserva estiver ausente e o estoque reservado estiver reconciliado com as reservas ativas, `ABSENT`. Bloqueios divergentes ou saldo sem confirmação seguem as tentativas do consumidor e a fila de falhas.

O consumidor usa long polling e confirma a mensagem após aplicar a transação ou identificar que o evento já foi processado ou superado. Mensagens que aguardam uma etapa e mensagens inválidas seguem a visibilidade e o redrive configurados na fila. Use `SAGA_SQS_TEST_MANIFEST` para testar com o perfil local da Saga.


## Descarte

O fluxo manual de remoção de workloads e recursos próprios está descrito em [Descarte do ambiente](deploy/DESTROY.md).
