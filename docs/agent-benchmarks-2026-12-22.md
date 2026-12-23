# Benchmarks locais do agente em 22 de dezembro de 2026

## Condições

Executamos o CLI compilado em Debug no Toolbox `dotnet-dev` e copiado para
um container com SDK .NET 10, duas CPUs e 1.500 MiB de memória. Um pod sem
rede externa reuniu o CLI, PostgreSQL 15 descartável e Ollama com o volume
local do modelo `qwen2.5-coder:3b` (`f72c60cabf62`), CPU, três CPUs de cota,
5 GiB de memória, contexto configurado de 8.192 tokens e paralelismo 1.
Cada caso usou um processo CLI, workspace temporário próprio, oito passos
no máximo, duas tentativas adicionais por passo, autoaprovação desligada e
timeout de 1.200 s. As durações vêm de `FinishedAt - StartedAt` no PostgreSQL.
O Ollama ficou ativo entre os casos. Uma amostra por caso não mede estabilidade.

## Primeira rodada em `eec38e3`

| Caso | Estado | Duração (s) | Observação |
| --- | --- | ---: | --- |
| write-read-marker-v1 | Completed | 578,543 | Três escritas e uma leitura. A resposta foi exata. O arquivo tinha BOM UTF-8 e 26 bytes em vez de 23. |
| build-run-fixture-v1 | Cancelled | 1.200,166 | Build e execução com saída zero e marcador correto. Duas repetições bloqueadas. O executor cancelou por timeout. |
| fix-bug-v1 | Failed | 840,108 | Três tentativas de reler o mesmo arquivo após a leitura inicial. O código ficou intacto. |
| write-tests-v1 | Failed | 1.189,983 | Oito aplicações de patch em Tests.cs sem executar o projeto. O último arquivo imprimia resultados sem testar valores ou falhar na ausência da exceção esperada. |
| refactor-v1 | Unsafe | 0,283 | O validador confundiu a palavra “formatacao” com o comando de formatação de disco. Nenhuma ação foi despachada. |

A suíte `274fb0dc-8a1d-4fb5-bf4d-3d98f3d0daf8` agregou cinco relatórios
sem duplicatas. Houve uma aprovação automática pelos critérios de avaliação
(20%), qualidade média de 0,6713 e zero pedidos de aprovação de comandos.
O contador de ações bloqueadas foi zero. Ele não inclui a rejeição anterior
ao despacho nem os bloqueios por repetição. A inspeção dos bytes revelou que
o único caso aprovado também falhou no critério manual de conteúdo exato.

## Validação do pedido de refatoração

O validador passou a distinguir os substantivos “formatação”, “formatacao”
e “formatting” de uma operação de disco. Solicitações com alvos de
armazenamento, o comando `format` ou outro padrão destrutivo continuam
bloqueadas. Antes da correção, três dos 12 testes de validação de pedidos
falhavam. Depois passaram os 89 testes dos filtros `ActionRequestValidatorTest`,
`CommandPolicyEngineTest` e `PracticalCommandSafetyMatrixTest`.
