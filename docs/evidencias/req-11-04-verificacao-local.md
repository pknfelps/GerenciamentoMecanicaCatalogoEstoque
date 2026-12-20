# Verificação local de Catálogo e Estoque — REQ-11-04

[README](../../README.md) · [Tarefa no Notion](https://app.notion.com/p/42490f7d0db6817f8790c0f26e4787a7)

Rodada de 15/12/2026 sobre o código `4b6516fea18fda19586531a74510f749d902e26b`, antes da edição documental. Aplicação, testes, SQL e workflows permaneceram sem alterações. O registro inclui resultados aprovados e falhas observadas; não comprova o aceite da versão entregue.

## Ambiente e seleção

Windows, SDK .NET 10.0.301, `dotnet-coverage` 18.8.0 e PostgreSQL 18.3 temporário em loopback/porta dinâmica. O Docker Linux estava desligado; a imagem PostgreSQL 16.15 de referência não foi exercitada. Os papéis init/app e os databases do host/testes eram próprios das instâncias temporárias.

O filtro foi `FullyQualifiedName!~OutboxPublisherTests&TestCategory!=AwsEmulator`. `CatalogStockTests` recebeu database vazio de inicialização e conexão do papel app. `OutboxPublisherTests` cria outro PostgreSQL por Testcontainers; essa classe e os casos SQS ficaram explicitamente fora da seleção, sem atribuição de aprovação.

## Resultados observados

| Verificação | Resultado |
| --- | --- |
| Build Release | Aprovado, zero erros e avisos. |
| Testes selecionados | 101 executados: **99 aprovados, dois falhos, zero ignorados**. |
| Cobertura parcial | 1.164 de 1.520 linhas de `GerenciamentoMecanicaCatalogoEstoque`, **76,58%**. A seleção parcial com falhas não atende ao aceite de cobertura ≥ 80% da entrega. |
| `/health/startup`, `/health/live`, `/health/ready` | HTTP 200 e `Healthy`. |
| `GET /Catalog` sem Bearer | HTTP 401. |
| Consulta do serviço seed por UUID | HTTP 200 com JWT Mechanic local, exatamente um registro/UUID esperado e campo `pricePerHour`. |
| Consulta do material seed por UUID | HTTP 200 com JWT Mechanic local, exatamente um registro/UUID esperado e campo `amount`. |
| OpenAPI público | Geração aprovada em 3.0, sete paths públicos, sem `/health/*` ou `/internal/*`. |
| Estrutura e referências | Seis seções na ordem do modelo, 29 referências locais/versionadas conferidas e nenhuma ausência de destino/âncora. |
| Exemplos PowerShell | 13 blocos sem erro de sintaxe; geração do JWT local executada em memória e claims conferidas sem exibir o token. |
| Manifestos Kubernetes | Overlays Hom e Prd renderizados por `kubectl kustomize`, sem aplicação no cluster. |

O host de consulta foi executado em nova instância temporária após a coleta, preservando os resultados da suíte sem repeti-la ou ocultar falhas. Workers Inbox/Outbox ficaram desabilitados e o JWT/banco eram locais. Host e bancos temporários foram encerrados; nenhum banco existente ou recurso AWS foi utilizado.

## Duas falhas de SQLSTATE

Os casos `TerminalReservationsKeepBothReferencesAndTheirOriginalPrices(True,Completed)` e `(False,Released)` verificam os itens históricos e tentam excluir fisicamente o serviço/material referenciados. A exclusão foi bloqueada pelas constraints esperadas, mas o PostgreSQL 18.3 retornou SQLSTATE **23001**, enquanto o teste exige **23503** (`ForeignKeyViolation`).

As diferenças reportadas foram os dois códigos por caso; as constraints esperadas são `order_reservation_services_service_id_fkey` e `order_reservation_materials_material_id_fkey`. A seleção nativa permanece registrada como falha; a conferência posterior com PostgreSQL 16.15 está descrita abaixo, sem modificar ou apagar esse resultado inicial.

## Arquivos e reprodução

Com as duas variáveis `CATALOG_STOCK_TEST_*` preparadas para database vazio/papel app, na raiz do serviço:

```powershell
dotnet-coverage collect 'dotnet test GerenciamentoMecanicaCatalogoEstoque.slnx -c Release --no-build --no-restore --filter "FullyQualifiedName!~OutboxPublisherTests&TestCategory!=AwsEmulator" --logger trx --results-directory artifacts/req-11-04/test-results' --settings coverage.config.xml --output artifacts/req-11-04/catalogo-estoque.cobertura.xml --output-format cobertura
```

| Saída local, ignorada pelo Git | Uso |
| --- | --- |
| `artifacts/req-11-04/test-results/*.trx` | 101 testes e diagnósticos das duas falhas. |
| `artifacts/req-11-04/tests-coverage.log` | Saída original da coleta falha. |
| `artifacts/req-11-04/catalogo-estoque.cobertura.xml` | Cobertura parcial do assembly de produção. |
| `artifacts/req-11-04/verification.json` | Versões, commit-base, contagens e verificações HTTP/contrato. O resultado distingue host aprovado de testes falhos. |
| `artifacts/req-11-04/openapi/openapi.json` | Contrato local, SHA-256 `f97e5b4dd5f90eb9a06f13c65180a9e02463fe536a0d750ff00b8d301fe8ef56`. |

O resumo versionado preserva a rastreabilidade. Os arquivos completos são resultados locais, ainda sem assets de release; nova rodada deve usar database de testes vazio e registrar suas próprias contagens. Tokens/chaves de ambiente real não fazem parte do registro.

## Aceite pendente

O README segue o modelo e documenta a propriedade dos dados, reserva/valores, coreografia, configuração, chamadas locais, contratos, operação e guia SQS. A conferência na referência PostgreSQL, a suíte completa SQS/outbox e a coleta aprovada de cobertura foram atendidas na revalidação abaixo. Permanecem pendentes os vínculos definitivos de release/OpenAPI/deploy em Hom.

O manifesto local é carregado pelas suítes; o host não configura endpoint/CA automaticamente a partir de `SAGA_SQS_TEST_MANIFEST`. O emulador foi exercitado na revalidação; um host avulso conectado a ele continua fora do percurso verificado. Postman/Swagger seguem REQ-11-09/REQ-11-10. A REQ-11-04 fica em revisão pelos aceites de entrega, sem push, PR, acompanhamento de CI ou operação AWS.

## Revalidação completa com Docker — 15/12/2026

Código verificado: `e6e7d345c9c828b6430f4661c2cb80bcc628134c`. Docker engine 29.6.1, PostgreSQL **16.15** criado pelo Testcontainers, sem as conexões externas de teste, e perfil central SQS com `--include-email --smoke`. O smoke aprovou envio/recebimento/confirmação, DLQ após cinco recebimentos e redrive. Os testes usaram as credenciais temporárias e a CA do manifesto sem desabilitar a validação TLS.

Resultado da solução completa, **sem filtro**: **110 aprovados, zero falhos e zero ignorados**. Cobertura de produção: **1.267/1.520 linhas, 83,36%**, com `coverage.config.xml` e `dotnet-coverage` 18.8.0. Inclui os dois casos de referências históricas, os testes de outbox e a categoria `AwsEmulator`. Os casos Completed/Released aprovaram o SQLSTATE esperado na versão de referência; não foi necessário alterar aplicação, SQL ou testes. A rodada no 18.3 não constitui certificação de suporte dessa versão.

```powershell
# Na raiz de Infraestrutura, antes de iniciar consumidores:
python local/saga/sqs.py up --include-email --smoke
# Na raiz de Catálogo e Estoque, com o perfil preparado:
Remove-Item Env:CATALOG_STOCK_TEST_DB_CONNECTION,Env:CATALOG_STOCK_TEST_APP_DB_CONNECTION -ErrorAction SilentlyContinue
$env:SAGA_SQS_TEST_MANIFEST = (Resolve-Path ../GerenciamentoMecanicaInfraestrutura/.aws-emulator/saga/endpoints.json).Path
dotnet-coverage collect 'dotnet test GerenciamentoMecanicaCatalogoEstoque.slnx -c Release --logger trx --results-directory artifacts/req-11-04/docker-20261215/test-results' --settings coverage.config.xml --output artifacts/req-11-04/docker-20261215/catalogo-estoque.cobertura.xml --output-format cobertura
# Na raiz de Infraestrutura, depois da suíte:
python local/saga/sqs.py down
```

Imagem PostgreSQL: `postgres@sha256:ca0bd484cb98bf4b24eb1010e73fb3fcbd6714d240fbc1a10eea5b7dbecb641d`. Imagem local do AWS Emulator: `sha256:a92e4bd5d864daa2ae084edd1ac11803804eed9867c439ede4a5a77c211e327f`, construída pelo inicializador da revisão de Infraestrutura `89ac6be7aa8e2ab5b0879ac2eb2869c9be5e7532`.

TRX, log original, Cobertura XML e `verification-docker.json` em `artifacts/req-11-04/docker-20261215/`, ignorados pelo Git. Log do preparo/smoke/encerramento em `Infraestrutura/artifacts/validacao-docker-20261215/`. Os containers PostgreSQL foram encerrados pela suíte; o perfil SQS de Catálogo foi encerrado antes de preparar a rodada de OS. Relatórios da execução nativa falha foram preservados.

O aceite local da suíte completa e do mínimo de cobertura está atendido. O comando documentado conecta os componentes do serviço ao transporte local, incluindo repetição, DLQ e redrive; não comprova integração com a conta AWS ou deploy em Hom.
