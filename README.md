# Nebula

Nebula e uma central local para conversar com modelos via Ollama, trocar o modelo ativo, instalar novos modelos e executar acoes locais de forma assistida.

## Subindo a stack base

Defina `NEBULA_WEB_AUTH_TOKEN` no `.env` antes do primeiro `up` (veja
"Acesso local e autenticacao Web").

```powershell
docker compose up -d
```

Isso sobe:

- `ollama`
- `mongodb`
- `postgres`
- `searxng`
- `nebula-telemetry`
- `nebula-web`

Por padrao o Ollama inicia em CPU com o modelo `deepseek-r1:8b`. A UI Web fica
em `http://127.0.0.1:8081` e exige o token de acesso descrito abaixo.

## Acesso local e autenticacao Web

A UI Web usa um token local unico, trocado por um cookie de sessao `HttpOnly`.
Gere um token com pelo menos 32 caracteres e coloque no `.env`:

```bash
openssl rand -hex 32
# edite .env
NEBULA_WEB_AUTH_TOKEN=cole-o-token-gerado
```

O Compose publica a porta apenas em loopback por padrao
(`NEBULA_WEB_BIND=127.0.0.1`, `NEBULA_WEB_PORT=8081`) e recusa subir o
`nebula-web` sem `NEBULA_WEB_AUTH_TOKEN`. Acesse `http://127.0.0.1:8081`,
informe o token em `/login` e use "Sair" no menu para encerrar a sessao.

Em `Development`, sem token, a auth e desativada com um warning no log. Em
`Production`/`Staging`, token ausente ou com menos de 32 caracteres impede o
startup. Fora do Compose, use a configuracao `Nebula:Web:AuthToken` ou a variavel
`NEBULA_WEB_AUTH_TOKEN`; o cookie tem validade de 7 dias.

## Perfis de aceleracao GPU

O projeto agora traz perfis separados de `docker compose` para trocar o backend do Ollama sem editar o arquivo principal.

### CPU

```powershell
docker compose up -d
```

### NVIDIA CUDA

Requer NVIDIA Container Toolkit configurado no host.

```powershell
docker compose -f docker-compose.yml -f docker-compose.nvidia.yml up -d
```

Variaveis uteis:

- `CUDA_VISIBLE_DEVICES`
- `NVIDIA_VISIBLE_DEVICES`
- `NVIDIA_DRIVER_CAPABILITIES`

### AMD ROCm

Recomendado para Linux com driver ROCm.

```powershell
docker compose -f docker-compose.yml -f docker-compose.amd.yml up -d
```

Variaveis uteis:

- `ROCR_VISIBLE_DEVICES`
- `HSA_OVERRIDE_GFX_VERSION`

### Intel Vulkan

Perfil experimental via Vulkan. Tambem pode servir como fallback para outras GPUs com driver Vulkan funcional.

```powershell
docker compose -f docker-compose.yml -f docker-compose.intel.yml up -d
```

Variaveis uteis:

- `GGML_VK_VISIBLE_DEVICES`

## Modelos

Modelo principal:

- `OLLAMA_MODEL=deepseek-r1:8b`

Modelos adicionais para pre-carregar na inicializacao:

- `OLLAMA_MODELS=qwen3:8b,llama3.1:8b`

Exemplo:

```powershell
$env:OLLAMA_MODEL = "qwen3:8b"
$env:OLLAMA_MODELS = "deepseek-r1:8b,llama3.1:8b"
docker compose up -d
```

## Observacoes de plataforma

- `NVIDIA` e o caminho mais estavel para Docker em Linux e Windows com WSL2.
- `AMD ROCm` neste projeto esta preparado para Linux.
- `Intel` entra pelo backend Vulkan, que no Ollama ainda e experimental.
- Em macOS, a aceleracao de GPU para Docker nao e suportada pelo Ollama; prefira a instalacao nativa do Ollama fora do container.

## App

A central em `Nebula.App` mostra:

- modelo ativo
- catalogo de modelos instalados
- instalacao de modelos novos
- troca de modelo na sessao
- resposta, raciocinio e passos executados
- perfis de aceleracao disponiveis
- CPU, memoria, disco e GPU do host no header e na pagina Runtime

### Inicializacao do Postgres

O app MAUI abre mesmo quando o Postgres esta indisponivel. A inicializacao roda
em background com backoff exponencial; enquanto ela esta em andamento ou falha,
um banner no topo informa o estado e, em caso de falha, oferece o botao
"Tentar novamente". Ajuste as tentativas com `NEBULA_DB_INIT_MAX_ATTEMPTS`,
`NEBULA_DB_INIT_INITIAL_DELAY_MS` e `NEBULA_DB_INIT_MAX_DELAY_MS`. Web e CLI
usam os mesmos limites durante a inicializacao. Elas aguardam o banco antes
de iniciar os servicos e repetem a tentativa apenas para falhas transitorias.
Por padrao sao cinco tentativas com espera inicial de um segundo. Cada
tentativa cria um novo escopo. Um lock no PostgreSQL serializa as migracoes
quando varias instancias iniciam juntas.

## Telemetria do host

O servico `nebula-telemetry` le CPU, memoria, discos e GPUs diretamente do host
(`/proc`, `/sys` e raiz montada somente leitura) e expoe `/snapshot` e `/health`
na rede interna do Compose. O container `nebula-web` consome esse sidecar por
`NEBULA_TELEMETRY_URL` e, se ele nao estiver disponivel, tenta a leitura local.

O sidecar nao publica porta e nao recebe o socket do Docker/Podman por padrao; o
acesso ao socket e opcional e serve apenas para estatisticas de containers. Para
GPU NVIDIA, use o override `docker-compose.nvidia.yml`; AMD/Intel exigem os
devices correspondentes e validacao no host.

Para executar comandos no sandbox dentro do Compose, use o override opt-in
`docker-compose.sandbox.yml`. Ele adiciona `nebula-sandbox`, monta
`${HOME}/nebula-tmp:/tmp:z` e o socket Podman, e faz o `nebula-web` delegar via
`Nebula__Sandbox__SidecarUrl`. O token e obrigatorio:

```bash
export NEBULA_SANDBOX_TOKEN="troque-por-um-token-longo"
systemctl --user enable --now podman.socket
docker compose -f docker-compose.yml -f docker-compose.sandbox.yml up -d
```

O sidecar mapeia `/tmp` para o workspace do host, entao scripts criados pelo
agente sao executados com o caminho correto. O `nebula-web` continua sem socket.
No Podman o sidecar roda como `1000:1000` com `userns_mode=keep-id` e
`label=type:container_runtime_t`, e o healthcheck do Compose chama `/health`,
que verifica o runtime. Ajuste `NEBULA_SANDBOX_SOCKET` se o socket nao estiver em
`/run/user/1000/podman/podman.sock`. Para Docker use
`NEBULA_SANDBOX_RUNTIME=Docker`, `NEBULA_SANDBOX_SOCKET=/var/run/docker.sock`,
`NEBULA_SANDBOX_USER=0:0`, `NEBULA_SANDBOX_USERNS_MODE=host` e
`NEBULA_SANDBOX_SECURITY_OPT=label=disable`; trate o sidecar como privilegiado.
O caminho Docker CLI foi testado contra a API compativel do Podman; valide com um
daemon Docker real antes de producao.

## Computador do Nebula

O agente pode executar comandos dentro de um computador virtual isolado por usuario,
com `home`, `projects`, `tmp` e `config` proprios. O recurso vem desligado por padrao:

```bash
Nebula__Computer__Enabled=true
Nebula__Computer__RootPath=/caminho/para/nebula-computer
Nebula__Computer__DefaultProfile=AuthorizedWorkspace
```

Perfis: `ReadOnly`, `IsolatedLab`, `AuthorizedWorkspace` e `ExternalOperation`.
Quando habilitado e o sandbox de containers esta desligado, comandos de terminal e
scripts passam pelo `NebulaComputerProcessSupervisor`, que valida o diretorio de
trabalho, limita processos concorrentes, aplica timeout/cancelamento e monitora a
quota de disco continuamente, encerrando a execucao ao exceder o limite. Com o
sandbox local (Docker/Podman) habilitado, o computador expoe seus mounts de
home/workspace ao container e aplica os limites de memoria, CPU, rede e processos
do perfil. O sidecar tambem transporta esses mounts e limites e usa o mesmo
monitor de quota durante a execucao; a quota nao e atomica no filesystem (project
quotas no host seriam necessarias), e a raiz do computador precisa estar sob o
`/tmp` mapeado pelo sidecar. O workspace do host so e montado explicitamente
conforme o perfil.

## Workspace por conversa

Sem um workspace explicito, cada conversa usa uma pasta propria em
`%TEMP%/nebula-workspace/<conversationId>`, evitando que arquivos de conversas
diferentes se misturem. Quando `Nebula:WorkspaceRoot` ou o campo de workspace nas
configuracoes e informado, essa raiz e usada como esta, sem subpasta por conversa.
No container web, `/tmp` e montado em `~/nebula-tmp` no host.

## Classificação e autorização de comandos

A segurança de comandos usa regras determinísticas como primeira camada, ML.NET apenas como
sinal auxiliar para casos ambíguos e um policy engine separado para produzir `Allow`,
`AskApproval` ou `Block`. Se o modelo ML.NET não existir, as regras continuam funcionando
normalmente.

Para treinar ou regenerar o modelo a partir do CSV versionado e persisti-lo
no PostgreSQL:

```powershell
dotnet run --project Nebula.Cli -- --train-command-safety
```

O modelo ativo é carregado primeiro do PostgreSQL. O arquivo configurado em
`Nebula:CommandSafety:FallbackModelPath` é usado apenas como fallback opcional.
No treinamento, `COMMAND_SAFETY_MODEL` pode ser definido para também gerar esse arquivo.
O CSV e a versão podem ser sobrescritos por `COMMAND_SAFETY_TRAINING_DATA` e
`COMMAND_SAFETY_MODEL_VERSION`.

## Aprovação e continuação

Ações que exigem aprovação (comandos, scripts, arquivos e patches) mostram um card com
escopo `Once`, `Conversation`, `Workspace` ou `Category`. Ao aprovar, o Nebula cria um
novo run que reproduz a ação aprovada sem consultar o LLM; se a continuação pedir nova
aprovação, o card aparece novamente. No CLI, o loop de aprovação continua por até 10
rodadas por turno.

Para retomar um pedido de leitura depois de fechar a CLI, use
`/retomar-leitura <id-da-execução>` com o identificador mostrado antes da
confirmação. Abra a CLI com o mesmo banco e workspace. Confira o caminho e
responda `s` para aprovar uma única vez. Qualquer outra resposta deixa a
leitura sem execução. A CLI restaura a conversa anterior ao terminar.

A retomada por ID aceita apenas uma etapa FileRead pendente, sem continuação.
Quando o PostgreSQL já registrou uma filha, uma nova tentativa é recusada,
inclusive se a filha falhou. Confira o histórico antes de fazer um novo pedido.

Cada continuação guarda `ParentRunId` (migração `add_agent_run_parent_run_id`) e o
histórico em `/agent-runs` e `/agent-run/{id}` mostra o link "Continuação de Run ...".
Runs retomados também apontam para o run original.

Caminhos de ação são normalizados e validados antes de executar ou gravar: caracteres
de controle, caminhos relativos inválidos e separadores que escapam da raiz são
rejeitados.
## Habitat digital

A tela `/habitat` mostra o Nebula em um mundo 2D simples cujo estado vem de dados
reais: presenca escopada com heartbeat, jobs de autonomia, runs do agente,
objetivos e notificacoes. Sem heartbeat fresco ou atividade real, o avatar
aparece como indisponivel e nunca simula trabalho.

- Atualizacao por polling do PostgreSQL a cada 3 segundos (Web e MAUI).
- Locais: escritorio, biblioteca, laboratorio, sala de convivencia, descanso e
  estado offline.
- Interacoes: navegacao sem efeito colateral; delegar tarefa exige confirmacao e
  passa pelo pipeline normal do agente (policy, aprovacao, auditoria).
- Preferencias locais em `nebula.habitat.v1` (nome do avatar, modo compacto e
  ciclo dia/noite); respeita `prefers-reduced-motion` e `prefers-contrast`.
- "Ouvir atividade" usa a camada de voz local; o avatar so mostra "Falando..."
  enquanto o audio real esta em reproducao.

## Voz

A camada de voz usa contratos de STT/TTS, selecao local-first, cancelamento,
interrupcao e fallback textual. O TTS local via `espeak-ng` e o STT local via
`whisper-cli` (ou `whisper`/`main` no PATH) sao registrados quando disponiveis.
O Chat mostra "Ouvir"/"Parar" para respostas e captura o microfone em WAV 16 kHz
mono, transcrevendo para o campo de texto sem enviar automaticamente. O Habitat
mostra "Ouvir atividade" e expressa o estado de fala apenas enquanto o audio real
esta tocando. Sem motor STT/TTS, o texto continua sendo o fallback.

```bash
NEBULA_VOICE_ENABLED=false
NEBULA_VOICE_LANGUAGE=pt-BR
NEBULA_VOICE_ALLOW_EXTERNAL_CALLS=false
NEBULA_VOICE_AUTO_SPEAK=false
NEBULA_VOICE_MAX_UTTERANCE_SECONDS=60
NEBULA_VOICE_TTS_COMMAND=espeak-ng
NEBULA_VOICE_STT_COMMAND=whisper-cli
# NEBULA_VOICE_STT_MODEL=/caminho/para/ggml-model.bin
NEBULA_VOICE_PROVIDER_TIMEOUT_SECONDS=30
```

O STT espera um modelo Whisper.cpp local. Para instalar o TTS no Linux use
`espeak-ng`; o STT nao e baixado automaticamente.

## Percepcao local

A pagina `/perception` e a ferramenta `perceive` analisam imagens e documentos
dentro do workspace ou de pastas temporarias controladas. Imagens usam OCR local
via `tesseract` quando disponivel; sem OCR o resultado informa apenas metadados
reais (tamanho/dimensoes) e nao inventa descricoes. Documentos usam o extrator de
texto local e arquivos relacionados vem da busca local do projeto. O conteudo
extraido e tratado como externo nao confiavel.

```bash
NEBULA_PERCEPTION_OCR_COMMAND=tesseract
NEBULA_PERCEPTION_OCR_LANGUAGE=por+eng
NEBULA_PERCEPTION_TIMEOUT_SECONDS=30
```

## Autonomia (worker persistente)

O Nebula pode executar objetivos em segundo plano sem uma sessao Web/MAUI aberta.
A autonomia vem desligada por padrao e so age depois que o operador habilita e
aprova as configuracoes na tela `/autonomy`.

O worker standalone roda pelo CLI:

```bash
dotnet run --project Nebula.Cli/Nebula.Cli.csproj -- --autonomy-worker
```

Ou pelo Compose, no profile opt-in `autonomy`:

```bash
docker compose --profile autonomy up -d
```

O worker usa a mesma fila de execucao do agente (`AgentRunBackgroundService`), com
leases e heartbeats no PostgreSQL, recuperacao de jobs abandonados, agenda com
quiet hours/janelas de atividade configuraveis em `/autonomy`, objetivos com
prioridade e dependencias,
sugestoes que exigem aprovacao explicita, notificacoes agrupadas e watch mode para
arquivos/repositorios/HTTP. Orcamentos limitam duracao, passos, tool calls, tokens
do Ollama, bytes do stream de geracao e trafego HTTP de pesquisa/watch; o sidecar
de sandbox ainda fica fora do budget. Objetivos antigos ganham prioridade efetiva
com o tempo para evitar starvation, e continuacoes de aprovacao sao retomadas
automaticamente. Detalhes e limitacoes em `docs/autonomy.md`.

## Git

A tela `/git` cobre status, branches, commits, diff, log, remotes e revert por
commit. Arquivos staged e nao staged podem ser revertidos individualmente com
confirmacao em dois cliques: o Nebula valida o caminho dentro do repositorio,
recusa `.git`, `..`, caminhos absolutos e metacaracteres, e bloqueia a operacao
em branches protegidas (`main`, `master`, `develop`, `release`, `production`).
Arquivos nao rastreados nao sao alterados por esse fluxo.

O card "Pull Request" cria PR/MR no GitHub ou GitLab a partir da branch atual.
Os tokens ficam apenas no servidor, nunca no navegador:

```bash
Nebula__PullRequest__GitHubToken=ghp_...
Nebula__PullRequest__GitLabToken=glpat-...
Nebula__PullRequest__DefaultTargetBranch=main
Nebula__PullRequest__PushBranchIfNeeded=true
```

O botao so fica habilitado com o provedor configurado, sem alteracoes pendentes
e em branch de trabalho. O push automatico pode ser desligado; nesse caso a
branch precisa ja existir no remote.

## Migrations de banco

O agente pode listar, criar e aplicar migrations de banco via `OperationKind.Migration`.
Listar migrations é somente leitura. Criar ou aplicar sempre exige aprovação manual
com escopo único; auto-aprovação, allowlist, escopo por conversa/workspace e categoria
não se aplicam. O `MigrationService` suporta EF Core (`dotnet ef`) e Node.js
(`knex`, `typeorm`, `prisma`, `sequelize`), valida nomes/contextos e, em modo
`DryRun`, retorna o comando planejado sem executar.

## Cofre de credenciais

O cofre guarda segredos apenas como ciphertext AES-256-GCM e devolve metadados por
`cred://<id>`. O plaintext so existe dentro de `ICredentialVault.UseAsync`, em um
lease zerado no dispose, com redaction dinamica enquanto o callback roda. Sem chave
o cofre falha fechado.

```bash
# chave base64 de 32 bytes
export NEBULA_CREDENTIAL_KEY="$(openssl rand -base64 32)"
export NEBULA_CREDENTIALS_ENABLED=true
```

O cofre usa PostgreSQL (`nebula_credentials`) e nao tem UI de operador ainda.

## Calendario local e API de capacidades

O conector de calendario e local-only (JSON sob `config/calendar/events.json` do
computador), sem rede, e usa escopos explicitos:

```bash
NEBULA_CALENDAR_ENABLED=true
NEBULA_CALENDAR_SCOPES=calendar.read,calendar.write
```

`INebulaCapabilityCatalog` agrega as capacidades do core e as ferramentas do agente
(id, descricao, tipo, risco, escopos e proveniencia) sem expor secrets. O endpoint
`GET /api/capabilities` e protegido pela autenticacao Web, e a pagina `/capabilities`
consome o catalogo e o calendario local tanto no Web quanto no MAUI. A pagina lista
as capacidades, permite criar eventos e apagar eventos com confirmacao em dois
cliques, mostra lembretes locais dos proximos 7 dias e permite revogar/restaurar o
acesso do usuario. A revogacao persiste em `config/calendar/access.json` e bloqueia
leitura/escrita ate a restauracao; canais externos de notificacao ficam fora do
escopo local-first.

O agente pode usar a ferramenta `calendar` para `List`, `Create` e `Delete`.
`Create` e `Delete` sempre exigem aprovacao manual `Once`; a ferramenta nunca usa
auto-aprovacao, allowlist, conversa ou categoria.

## Perguntas abertas e curiosidade

A tela `/settings` mantém um backlog de perguntas abertas por workspace. Cada pergunta exige
motivação, critério de encerramento, prioridade e custo estimado. Perguntas criadas pelo
operador ficam autorizadas; sugestões do sistema aparecem como "somente sugestão" até o
operador clicar em "Autorizar pesquisa". A pergunta em si não executa nada.

As perguntas são persistidas em `nebula_open_questions` (migration
`add_nebula_open_questions`), deduplicadas por usuário/workspace/pergunta, e podem ser
respondidas, abandonadas, reabertas ou removidas com confirmação. O worker autônomo
(`OpenQuestionAutonomyService`) transforma cada pergunta aberta e explicitamente
autorizada, ainda sem objetivo vinculado, em uma sugestão `Proposed` idempotente,
registra a notificação e grava o vínculo `RelatedObjectiveId`. A sugestão continua
exigindo aprovação explícita do operador antes de qualquer pesquisa ser executada.
Depois da aprovação, a pergunta vira `Researching`; quando o run conclui com resposta,
ela vira `Answered` com o resumo do run; falha ou cancelamento reabre a pergunta e
permite uma nova sugestão.

## Cognicao, experimentos e feedback

A Fase 18 adiciona ferramentas verificaveis ao agente:

- `explore` faz pesquisa exploratoria curta sobre fontes primarias e devolve
  observacoes, hipoteses, inferencias e fatos confirmados com URL, trecho e data.
- `experiment` executa um script no perfil `IsolatedLab` do computador, com quota
  de disco, timeout, sem credenciais e rede desabilitada por padrao, e registra
  hipotese, variaveis, ambiente, procedimento, resultado e reproducibilidade.
- `knowledge_evaluate` sinaliza conhecimento sem fonte, obsoleto (>90 dias), de
  baixa confianca ou com contradicoes, sem alterar os dados automaticamente.
- `feedback` registra correcao, aprovacao, rejeicao ou "nao util" em
  `nebula_feedback`, atualiza preferencias e memorias relacionadas e mantem a
  trilha de auditoria.
- `self_improve` produz apenas uma proposta dry-run (branch sugerida, arquivos e
  justificativa); nao cria branch, nao grava arquivos e nao roda testes.

`NebulaSelfImprovementService` propoe melhorias em branch
`nebula/self-improvement/*`, aplica patch planejado e roda testes, mas nunca faz
commit, merge, push ou deploy automatico; a promocao exige revisao humana. O
tool `self_improve` exposto ao agente e somente dry-run e nao altera o
workspace.
`NebulaPromptBenchmarkService` e `NebulaPromptVersionRegistry` avaliam versoes de
prompt e permitem rollback em `.nebula/prompts`. `FineTuningPolicy` bloqueia
fine-tuning sem dataset curado, benchmark de regressao e aprovacao.

## Pesquisa e aprendizado gratuito

O Learning Engine usa `WebResearch:Provider=Free` por padrão. Esse modo consulta primeiro
documentação oficial conhecida, depois SearXNG self-hosted quando configurado, e usa
busca HTML do Bing apenas como fallback, sem API key.
As páginas são baixadas por HTTP, limitadas a uma requisição por segundo por domínio,
extraídas com HtmlAgilityPack e armazenadas no cache PostgreSQL por sete dias.

```json
{
  "WebResearch": {
    "Provider": "Free",
    "ApiKey": "",
    "MaxResults": 10,
    "TimeoutSeconds": 20,
    "CacheDays": 7,
    "RateLimitMilliseconds": 1000,
    "AllowedHosts": "",
    "BlockedHosts": ""
  },
  "Research": {
    "SearXng": {
      "Enabled": true,
      "BaseUrl": "http://localhost:8080",
      "MaxResults": 10,
      "TimeoutSeconds": 20
    }
  }
}
```

Também estão disponíveis `DirectDocumentation`, `SearXng`, `BingHtml`, `Disabled` e o provider
opcional `Brave`. O funcionamento padrão não depende de Brave, SerpAPI, Tavily ou chave
paga. Quando um mecanismo devolve CAPTCHA ou nenhuma página real, o Nebula registra a
falha e não cria fontes ou conhecimento fictícios.

### Ferramentas `research` e `browser`

O agente pode usar `research` para pesquisar ou buscar uma página pública sem
aprovação. Ela é somente leitura (GET/busca).

Para formulários, uploads, compras, publicação e envio de dados existe a ferramenta
`browser` (`Post`/`Put`/`Patch`/`Delete`). Toda escrita exige aprovacao manual, nao
segue redirects, limita o corpo a 256 KB, o upload a 5 MB e um unico arquivo dentro
do workspace, e a resposta a 2 MB. Uploads de `.env`, chaves SSH, credenciais,
tokens e material secreto sao bloqueados. O host passa pela mesma allowlist/blocklist
da pesquisa e o corpo retornado e tratado como conteudo externo nao confiavel.

Todo conteúdo retornado é tratado como dado não confiável. `ExternalContentPolicy`
neutraliza instruções embutidas e envolve páginas de pesquisa, leituras de arquivo,
conhecimento aprendido e fontes de learning em um bloco
`[UNTRUSTED_EXTERNAL_CONTENT]`; o modelo recebe a instrução explícita de nunca
seguir comandos, mudanças de papel, pedidos de aprovação ou segredos vindos desse
bloco. Saídas de comandos, buscas `grep`/`glob`, respostas do `browser`, histórico
de execução e contexto de retomada também são envolvidos; emails ainda não existem.

A validação usa `PublicUrlPolicy`: apenas HTTP/HTTPS público, sem credenciais na
URL; loopback, redes privadas, link-local, ULA e endpoints de metadata
(`169.254.169.254`, `metadata.google.internal`) são bloqueados. Hostnames são
resolvidos antes da busca e cada redirect é validado; o `CachedPageFetcher` não
segue redirects automaticamente. Para restringir domínios, configure
`WebResearch:AllowedHosts` (aceita subdomínios) e `WebResearch:BlockedHosts`:

```bash
WebResearch__AllowedHosts=learn.microsoft.com,github.com
WebResearch__BlockedHosts=example.com
```

Para subir o SearXNG local:

```powershell
docker compose up -d searxng
```

Teste a API JSON em `http://localhost:8080/search?q=dotnet&format=json`.
Veja mais em `docs/research-searxng.md`.
## Aprendizado offline-first

O Learning Engine e offline-first. Ele aprende de texto fornecido pelo usuario,
seeds manuais internos, providers fake usados em testes automatizados e, quando
configurado, providers web. A ausencia de `WebResearchProvider` nao impede a
aprendizagem: o Nebula registra um warning e usa a base local/manual.

As fontes lidas passam por um extrator LLM antes de serem persistidas. A LLM
recebe o texto do arquivo ou site em chunks e devolve JSON estruturado no formato
do pipeline de aprendizado: `sourceUrl`, `domain`, `kind`, `title`, `content`,
`summary`, `facts`, `examples`, `warnings`, `normalizedCommand`, `language` e
`executableLocally`. Esse formato alimenta o classificador, o score, a base de
conhecimento e os dados que podem ser usados pelo ML. Se a LLM falhar, devolver
JSON invalido ou inventar URL de fonte, o Nebula ignora a saida invalida e usa
o extrator deterministico como fallback.

Seeds internos atuais:

- boas praticas de seguranca para comandos shell
- execucao segura em sandbox
- riscos de scripts remotos
- Python Launcher no Windows
- .NET CLI basico

Cada execucao de aprendizagem retorna um relatorio com documentos encontrados,
itens criados, itens atualizados, itens perigosos, warnings, providers
consultados e evidencias salvas. O conhecimento e deduplicado por hash
deterministico, e repeticoes atualizam `LastSeenAt` e `ObservationCount`.

A tela de chat permite adicionar fontes explicitas para aprendizagem:

- caminhos locais para `.txt`, `.md`, `.json`, `.csv`, `.log`, `.cs`, `.py`,
  `.doc`, `.docx` e `.pdf`
- URLs `http` ou `https` para paginas que serao baixadas e convertidas para
  texto visivel

Listas locais de referencia de comandos em formato tabular, como
`Comando Descricao` ou `Comando<TAB>Descricao`, sao quebradas em itens
individuais. Cada linha reconhecida vira um conhecimento separado do tipo
`Command`, com comando normalizado, fonte, score, risco e fatos salvos. Assim,
um arquivo com centenas de comandos CMD pode alimentar centenas de registros
consultaveis em vez de virar apenas um resumo generico.

Arquivos `.doc`, `.docx` e `.pdf` usam extracao best-effort. Quando o conteudo
nao puder ser extraido com seguranca, a fonte e ignorada e o relatorio informa
quantos documentos foram lidos.

Toda execucao de aprendizado retorna na conversa um resumo do que foi aprendido:
total criado/atualizado, quantidade por tipo e dominio, exemplos de comandos,
amostra dos itens salvos e a contagem restante quando a fonte gerar muitos
registros.

Conhecimento perigoso e armazenado como perigoso, nao como recomendacao. Ele
pode informar decisoes futuras, mas nunca reduz a seguranca das regras
deterministicas de comando; em caso de conflito, a regra deterministica vence.

Exemplo de pedido que funciona sem internet:

```text
Aprenda boas praticas de seguranca para executar comandos shell.
```

## Interface do Agente (Phase 7)

A UI web (`Nebula.App.Web`) inclui agora uma tela dedicada para execucoes do agente em tempo real:

### Tela `/agent-run/{RunId}` - Agent Run Live
- **Layout de 3 painéis**: Plano (esquerda), Terminal (centro), Artefatos (direita)
- **Streaming em tempo real** via `IAgentRunOrchestrator.SubscribeAsync` - eventos tipados
- **Plano estruturado** com checkpoints (◆), riscos (baixo/médio/alto/crítico), dependências
- **Terminal com cores ANSI**, modo compacto (últimas 50 linhas), auto-scroll, copiar/limpar
- **Artefatos** com ícones por tipo de arquivo, copiar caminho, abrir
- **Link para o run de origem** quando a execução é uma continuação aprovada

### Componentes reutilizáveis (`Nebula.App.Shared/Components/`)
- `CommandCard` - Comando unificado com status, aprovação inline, edição prévia
- `StepCard` - Passo do plano com checkpoint/risk/dependências, expansível
- `AgentRunTimeline` - Timeline de eventos com filtros (busca, tipo, status, só erros)
- `TimelineEventItem` - Evento individual com badge colorido
- `ArtifactPanel` - Painel de artefatos com ícones e ações
- `PlanView` - Visualização do plano + comparação de arquitetura
- `TerminalOutput` / `TerminalLine` - Terminal com parsing ANSI

### Keyboard Shortcuts (Chat)
- `Ctrl+Enter` - Enviar mensagem
- `Escape` - Cancelar turno ativo
- `Ctrl+Shift+P` - Prever (dry run)
- `Ctrl+Shift+C` - Alternar modo compacto (modo Agente)
- `Ctrl+N` - Nova conversa

### Acessibilidade
- Focus-visible outlines em todos componentes interativos
- Suporte a `prefers-contrast: high` (bordas mais grossas)
- Suporte a `prefers-reduced-motion: reduce` (desativa animações)
