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

As diferenças reportadas foram os dois códigos por caso; as constraints esperadas são `order_reservation_services_service_id_fkey` e `order_reservation_materials_material_id_fkey`. A suíte permaneceu falha. É necessário conferir na referência PostgreSQL 16.15 antes de concluir se há ajuste de compatibilidade a realizar; o resultado não foi tratado como regressão comprovada da regra de reserva nem como aprovação do teste.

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

O README segue o modelo e documenta a propriedade dos dados, reserva/valores, coreografia, configuração, chamadas locais, contratos, operação e guia SQS. Permanecem pendentes a conferência das falhas na versão PostgreSQL de referência, suíte completa SQS/outbox, coleta aprovada de cobertura e vínculos definitivos de release/OpenAPI/deploy em Hom.

O manifesto local é carregado pelas suítes; o host não configura endpoint/CA automaticamente a partir de `SAGA_SQS_TEST_MANIFEST`. O emulador e um host avulso conectado a ele não foram exercitados nesta rodada. Postman/Swagger seguem REQ-11-09/REQ-11-10. A REQ-11-04 fica em revisão, sem push, PR, acompanhamento de CI ou operação AWS.
