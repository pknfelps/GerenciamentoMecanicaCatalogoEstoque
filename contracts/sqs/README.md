# Contratos SQS de Catálogo e Estoque

## Mensagens publicadas

| Tipo | Consumidor | Contrato | Exemplo |
| --- | --- | --- | --- |
| `ReservationReleased` | OS | [Esquema v1](v1/ReservationReleased.schema.json) | [JSON](v1/ReservationReleased.example.json) |
| `ReservationReopened` | OS | [Esquema v1](v1/ReservationReopened.schema.json) | [JSON](v1/ReservationReopened.example.json) |
| `ReservationCompensated` | OS | [Esquema v1](v1/ReservationCompensated.schema.json) | [JSON](v1/ReservationCompensated.example.json) |
| `ReservationCompleted` | Pagamento | [Esquema v1](v1/ReservationCompleted.schema.json) | [JSON](v1/ReservationCompleted.example.json) |

## Mensagens recebidas

- `RepairCompleted` de OS. [Esquema v1](https://github.com/pknfelps/GerenciamentoMecanicaOS/blob/develop/contracts/sqs/v1/RepairCompleted.schema.json)
- `QuoteRejected` de Pagamento. [Esquema v1](https://github.com/pknfelps/GerenciamentoMecanicaPagamento/blob/develop/contracts/sqs/v1/QuoteRejected.schema.json)
- `QuoteChangesRequested` de Pagamento. [Esquema v1](https://github.com/pknfelps/GerenciamentoMecanicaPagamento/blob/develop/contracts/sqs/v1/QuoteChangesRequested.schema.json)
- `CompensateQuote` de Pagamento. [Esquema v1](https://github.com/pknfelps/GerenciamentoMecanicaPagamento/blob/develop/contracts/sqs/v1/CompensateQuote.schema.json)

## Compatibilidade

Os contratos começam em `schema_version: 1`. O consumidor aceita a ausência de campos opcionais conhecidos e ignora campos adicionais desconhecidos. Campos obrigatórios mantêm o mesmo tipo e significado dentro da versão.

Para uma mudança incompatível, publique um novo esquema e implante primeiro o consumidor com leitores para as duas versões. Depois publique a nova versão no produtor, mantendo o leitor anterior durante a janela de retenção e redrive.

Se a versão for desconhecida, o leitor devolve um erro com `message_type` e `schema_version`. O consumidor deve registrar esses campos e deixar a mensagem seguir a política de retentativa e DLQ. O `message_id` do corpo permanece o mesmo em cada reenvio.
