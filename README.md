# Catálogo e Estoque

Catálogo, estoque e reservas da oficina. A solução GerenciamentoMecanicaCatalogoEstoque.slnx contém a base executável .NET 10 da Fase 4.

## Projetos

- `src/GerenciamentoMecanicaCatalogoEstoque` — Catálogo, estoque e reservas da oficina.

## Build e execução local

Com o SDK do .NET 10 instalado, compile a solução a partir da raiz do repositório.

```bash
dotnet build GerenciamentoMecanicaCatalogoEstoque.slnx -c Release
```

Execute o serviço e consulte `GET /health/live` para conferir se o processo está rodando.

```bash
dotnet run --project src/GerenciamentoMecanicaCatalogoEstoque --no-launch-profile -- --urls http://127.0.0.1:8080
```
