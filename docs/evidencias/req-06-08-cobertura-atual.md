# REQ-06-08 — Cobertura preservada de Catálogo e Estoque

SHA efetivamente testado pela CI: `b040e9a2a33a1b69b1eda39003c6f79c4bec3e06`. Candidato conferido nesta preparação: `dee870045e8a3967501b6056c390ef0c1c6e0868`. São revisões distintas: a comparação Git confirmou igualdade de todos os arquivos de produção, testes, projetos/dependências, filtros e demais entradas rastreadas, com exceção dos caminhos explicitamente fora da coleta listados no manifesto. As diferenças atuais são somente o pin de deploy/validação de acesso da REQ-09-02 e sua documentação; não foi alegada igualdade da árvore Git inteira.

## Resultados individuais

| Componente | Testes aprovados | Linhas Cobertura | Cobertura |
| --- | ---: | ---: | ---: |
| Catálogo e Estoque | 179 | 1645/1885 | 87.27% |

Todos os contadores TRX das suítes preservadas têm total = executados = aprovados, zero falhos/ignorados. O limite é conferido por inteiros: linhas cobertas × 5 ≥ executáveis × 4. Não há média entre serviços.

## Fonte e integridade

[CI/artefato original](https://github.com/pknfelps/GerenciamentoMecanicaCatalogoEstoque/actions/runs/52307240524/artifacts/18054362832), run `52307240524`, tentativa 1, artifact ID `18054362832`, arquivo `coverage-b040e9a2a33a1b69b1eda39003c6f79c4bec3e06`. SHA-256 do ZIP original `a307c3a756e0509738e84339e622a92e4f07ebd6a47480b6fbfa7139420808cf`. Arquivo já preservado na auditoria anterior e revalidado localmente; nenhuma CI foi consultada/acompanhada ou disparada nesta preparação.

O novo pacote conserva o ZIP original em `source-artifact/coverage.zip` e os XMLs/TRX/resumo padrão byte a byte. Acrescenta filtro versionado correspondente, prova dos inputs Git e proveniência distinta de teste/candidato. `SHA256SUMS` cobre todos os arquivos. Os pacotes de 27/12 e os registros `req-06-08-cobertura-local.md/json` permanecem históricos e intactos. Perfis suplementares antigos não foram apresentados como teste atual; este pacote usa a suíte padrão da CI e, em OS, seu complemento original do Compositor.

## Pacote preparado

`coverage-catalogo-estoque-b040e9a2a33a1b69b1eda39003c6f79c4bec3e06.zip` — 253311 bytes, SHA-256 `4356ea0a76cbc1e0a6120717ccca2e9c5fda5f73d8ce04ae832088ce8f92beeb`. Cópias em `artifacts/req-06-08/release-assets/` deste serviço e de Infraestrutura, ignoradas pelo Git. Nenhuma URL de release inexistente foi criada.

## Limites e próximos passos

Não houve nova execução de aplicação/CI, publicação, tag/release, cobrança ou alteração de Hom. A conferência local compreende hashes/ZIPs, TRX estritos, assemblies, mínimo individual, derivação Compositor, equivalência dos inputs e testes do verificador. Os relatórios são de execução anterior já aprovada; a documentação posterior não muda o SHA testado. Mudanças futuras nos inputs da cobertura exigem reavaliar/recolher localmente; a nova prova remota fica dispensada conforme orientação do usuário.

Revisar/integrar a documentação, aprovar a seleção final e só depois anexar os ZIPs/sidecars às releases quando autorizado. Confirmar URLs existentes no README antes de encerrar os critérios de publicação. Não é necessário subir Hom para este fechamento.

## Verificações locais desta atualização

**16 testes aprovados**, zero falhos/ignorados: dez cenários de integridade dos pacotes e seis testes do verificador de cobertura. Os negativos rejeitaram hashes/bytes alterados, SHA divergente, mistura de assembly, caminho de escape, alteração do manifesto de inputs, falha/ignorados no TRX e cobertura nativa insuficiente. Conferidos 149 caminhos relativos, cópias dos quatro pacotes nos proprietários, determinismo para as mesmas entradas e preservação byte a byte dos quatro ZIPs históricos e snapshots centrais. Os XMLs/TRX originais da CI não foram reescritos. `git diff --check` aprovado; alterações restritas a Markdown/JSON. Docker respondeu, mas não foi necessária nova suíte/container: os relatórios existentes já aprovados têm inputs correspondentes, e esta mudança é documental/empacotamento.
