# Memoria autobiografica

## Limites dos stores existentes

- `UserMemoryService` conserva preferencias explicitas por usuario (idioma,
  estilo, nivel de detalhe e tolerancia a autonomia). Nao e uma cronologia de
  tarefas nem recebe eventos de execucao.
- `WorkspaceMemoryService` conserva comandos, scripts, portas e estrategias que
  funcionaram em um workspace. Seu escopo e o workspace, sem contexto de
  conversa ou resultado narrativo completo.
- `KnowledgeQueryService` consulta conhecimento reutilizavel com fontes,
  confianca e verificacao; `IKnowledgeStore` e a base semantica existente. O
  conhecimento e separado dos episodios que podem ter originado uma observacao.
- `IAgentRunStore` conserva execucoes operacionais, passos, aprovacoes e
  artefatos para retomada e auditoria. `ConversationTurn` e o resultado de
  interface de uma execucao; nenhum dos dois tem politicas de retencao episodica.

## Episodios

`NebulaAutobiographicalEpisode` e uma projecao curta de uma execucao de agente
concluida. O registro inclui usuario, conversa, run, workspace, objetivo,
acoes, observacoes, resultado, participantes, referencias de evidencia,
confianca, proveniencia e expiracao. Ele nao substitui `AgentRun`, conhecimento
ou preferencias.

O runner grava um episodio somente quando o status final e `Completed`; dry-runs,
falhas e cancelamentos nao geram episodios. O ID da requisicao e a chave de
idempotencia. Prompt, observacoes e resultado passam por redacao de segredos e
limites de tamanho; evidencias armazenam IDs, tipo de operacao e hash, nao stdout,
stderr ou conteudo de arquivos. A confianca reflete a presenca de evidencias
deterministicas, nao uma certeza sobre fatos pessoais.

`nebula_episodes` e particionada por `UserId` nas consultas e indexada por
usuario, conversa, workspace e data. Leituras ocultam episodios expirados; a
limpeza fisica e explicita por `DeleteExpiredAsync`. O prazo inicial padrao e de
180 dias. IDs ja associados a outro usuario sao rejeitados.

## Recuperacao contextual

`NebulaEpisodeRecallService` busca episodios somente do usuario atual e consulta
os escopos da conversa e do workspace atual. Uma busca textual deterministica
pontua correspondencia em objetivo, acao, observacao e resultado; o ranking
combina relevancia textual, recencia, confianca registrada e proximidade do
escopo. Vetores locais nao sao exigidos. O planner recebe ate cinco episodios
com a fonte, data, evidencias, confianca e explicacao dos termos/escopo que
causaram o match, e e instruido a verificar lembrancas contra o workspace atual.

## Memoria semantica e revisao

Ao criar um episodio, o resultado registrado e salvo como uma proposta semantica
deduplicada por usuario/workspace/conteudo. A proposta aponta para o episodio
origem e preserva proveniencia e confianca observada. Ela nao e recuperavel pelo
planner ate o operador confirma-la em Settings. Confirmacoes valem por 90 dias;
quando ficam antigas, deixam de ser injetadas e voltam para a fila de
revalidacao. Propostas podem ser rejeitadas.

Cada fato carrega `Kind` (`Observed` para um episodio, `Synthesized` para um
grupo consolidado e `Inferred` reservado) e `Sensitivity`. `ProposeSynthesizedAsync`
cria, sob demanda, um conceito sintetizado por grupo consistente de episodios:
uma declaracao canonica deterministica, confianca media e a lista completa de
episodios de origem. A sintese nunca confirma, funde ou apaga os episodios.

`NebulaMemorySensitivityClassifier` e deterministico e marca como sensiveis
memorias com credenciais, tokens, chaves privadas, caminhos sensiveis (`.ssh`,
`id_rsa`, credenciais), e-mails, telefone, CPF ou numeros de cartao. Memorias
sensiveis continuam revisaveis e confirmaveis, mas nunca sao recuperadas
automaticamente nem injetadas no prompt.

Propostas cujo episodio de origem participa de um conflito de sucesso/falha
detectado passam para `Conflicted` em vez de `Confirmed`. A UI mostra o aviso e
oferece "Resolver e confirmar", que so confirma quando a analise deixa de
detectar o conflito; caso contrario, a proposta permanece em conflito.

## Memoria procedimental e playbooks

`NebulaProceduralMemoryService` deriva um playbook proposto apenas de um episodio
concluido que tenha acoes e evidencias. Cada item guarda workspace, objetivo,
pre-condicoes, etapas observadas, nivel de risco (inicialmente `Unassessed`),
avisos de risco, versao, confianca, episodios de origem e referencias de
evidencia. A chave deterministica deduplica o mesmo playbook por usuario,
workspace e conteudo. Playbooks importados voltam para revisao.

O agente so recupera um playbook apos confirmacao explicita em Settings e apenas
no workspace correspondente. Confirmacoes expiram para recall apos 90 dias e
voltam para revalidacao. Playbooks sao orientacao contextual: nao autorizam nem
reexecutam comandos; cada acao passa pelas politicas e aprovacoes atuais. A
interface de revisao mostra pre-condicoes, etapas, risco, versao e evidencias.
Exportacao, importacao e exclusao do operador incluem estes registros.

## Analise de consolidacao

`NebulaEpisodeConsolidationService` compara episodios recentes do usuario no
workspace atual. A analise lexical agrupa objetivos/resultados semelhantes e
sinaliza pares com objetivo parecido e sinais opostos de sucesso/falha. Settings
mostra as fontes e os resultados para revisao. A analise e sob demanda e
somente advisory: nao altera, funde ou apaga episodios e nao confirma propostas.
Os conflitos detectados sao possiveis sinais lexicais, nao conclusoes factuais.

`AnalyzeEpisodeAsync` compara apenas o episodio recem-gravado com os episodios
recentes do workspace; quando detecta conflito, a proposta semantica
correspondente e marcada como `Conflicted` no proprio fluxo de gravacao. A
analise completa (`AnalyzeAsync`) e `GetConflictingEpisodeIdsAsync` continuam
disponiveis para revisao manual e para o bloqueio de confirmacao. A UI oferece
tambem "Gerar conceitos sintetizados" para transformar grupos consistentes em
propostas `Synthesized` sujeitas a confirmacao.

A consolidacao ainda cria cada proposta a partir de um episodio por vez. Ela nao
combina evidencias de varios episodios em uma memoria, nao bloqueia
automaticamente uma proposta quando surge um conflito posterior e nao classifica
inferencias sensiveis.

## Inspecao, correcao e esquecimento

Settings expoe uma linha do tempo por usuario com episodio, objetivo, acao,
observacao, resultado, workspace/conversa, confianca, proveniencia e referencias
de evidencia. O operador pode corrigir a acao e o resultado. A correcao atualiza
o episodio com proveniencia `operator-correction`, remove fatos/playbooks que
apontavam para o conteudo anterior e cria novas propostas que precisam de
confirmacao.

Cada correcao gera um registro versionado (`nebula_episode_corrections`) com a
acao/resultado/proveniencia anteriores e corrigidos, data, origem e um snapshot
das memorias semanticas e procedimentais invalidadas naquele momento. O
historico e carregado sob demanda por episodio em Settings ("Historico de
correcoes"), ordenado da versao mais recente para a mais antiga, e acompanha o
pacote de exportacao/importacao do operador. Importacoes remapeiam ids de
episodio e de memorias invalidadas de forma deterministica.

O operador tambem pode esquecer episodio, fato semantico ou playbook
individualmente. Esquecer um episodio remove os fatos e playbooks derivados
daquele episodio e o seu historico de correcoes. Exclusao global continua
removendo todos os registros de memoria do usuario.

## Ainda nao implementado

Esta etapa ainda nao detecta contradicoes semanticamente robustas nem inferencias
sensiveis. A interface de inspecao e embutida em Settings e nao oferece uma
pagina dedicada para explorar o episodio de origem.
