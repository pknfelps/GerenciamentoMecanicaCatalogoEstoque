# REQ-08-12 — Evidências de entrega de Catálogo e Estoque

[Manifesto local](req-08-12-ciclo-entrega.json) · [Cobertura e proveniência](req-06-08-cobertura-atual.md) · [Relatório central base integrado](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/1dabf4a84b22e2a8fd51d4f70bc10448e08fdc01/docs/evidencias/req-06-08.md). [Relatório final do ciclo por commit](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/blob/152c4faa58f69d7be21559b6a168848a7f6d51fc/docs/evidencias/req-08-12.md). O commit está preparado localmente; o link ficará acessível após push e deve ser integrado antes da publicação.

## Deploy efetivamente avaliado em Hom

| Componente | Commit implantado | Digest | Deployment / execução |
| --- | --- | --- | --- |
| catalogo-estoque | `6077fa29757891647e1d9e0b77076f1d066d5046` | `sha256:135e5054320442172f8292314a5cb23b2c38905ef0a157667a6e97bdd118f1a7` | [catalogo-estoque/catalogo-estoque](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/52364029819/attempts/1) |

O manifesto registra os links reais de CI, commit testado e artefato de cobertura do recibo de cada deploy. O pacote de cobertura separado usa a fonte já conferida na REQ-06-08: `b040e9a2a33a1b69b1eda39003c6f79c4bec3e06`. Em Pagamento a CI citada pelo último deploy é posterior à CI preservada no pacote de cobertura; os dois SHAs e as métricas permanecem separados. Não se declara que são a mesma execução.

BDD integrado [52976524093](https://github.com/pknfelps/GerenciamentoMecanicaInfraestrutura/actions/runs/52976524093): **2/2 aprovados**, com Mercado Pago simulado. Pagamento foi restaurado para Staging ao final; sua revisão de Deployment mudou de 3 para 4, mantendo a imagem do rollout. O ambiente foi descartado posteriormente. Estes são resultados anteriores, sem nova execução ou cobrança nesta preparação.

Candidato integrado antes desta alteração documental: `b7695852e94107a1c096a980a31c7fac3e065fed`. Os inputs de cobertura continuam equivalentes; as diferenças adicionais desde o candidato da REQ-06-08 são README/docs, listadas no manifesto. O SHA da futura tag permanece **a selecionar**, sem confundir candidato com revisão implantada. Nova validação remota que exigisse subir Hom está formalmente dispensada pelo usuário; testes locais por alteração de código continuam pertinentes.

## Anexos locais e publicação

| Arquivo | SHA-256 | Diretório |
| --- | --- | --- |
| `evidence-catalogo-estoque-hom-2026-12-31.zip` | `e042422a0eb4abbca6804b420f774c81e90a9e1de7730ef60d537976bf1e8794` | `artifacts/req-08-12/release-assets/` |
| `coverage-catalogo-estoque-b040e9a2a33a1b69b1eda39003c6f79c4bec3e06.zip` | `4356ea0a76cbc1e0a6120717ccca2e9c5fda5f73d8ce04ae832088ce8f92beeb` | `artifacts/req-06-08/release-assets/` |

Cópias locais no proprietário e em Infraestrutura; cada ZIP tem sidecar `.sha256`. Binários ignorados pelo Git. O pacote de entrega conserva recibos originais de deploy com hashes/origem; o de cobertura conserva os relatórios/TRXs e sua proveniência. As URLs de Actions são históricas e os artefatos podem expirar; os ZIPs locais preservam seus bytes.

Próxima etapa: integrar documentação, aprovar versão/SHAs, criar tags/releases **somente quando autorizado**, anexar os dois ZIPs e sidecars e preencher URLs reais no manifesto/README. Release e downloads estão `null`; não há link fictício nem publicação realizada. O relatório e anexo centrais de Infraestrutura devem ser vinculados pela URL imutável da publicação. O README aponta para esta preparação enquanto isso.
