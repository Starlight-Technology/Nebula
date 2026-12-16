# Decisões de engenharia

## 2026-12-16 — recuperação por atividade do worker

A idade do pedido não distingue inferência lenta de processo morto. O PostgreSQL usa seu relógio para renovar LastHeartbeatAt e comparar o prazo de 90 s, equivalente a seis intervalos de 15 s. O índice parcial restringe a busca aos registros sem término. InterruptedAt é um token de concorrência para impedir que um contexto antigo regrave o resultado recuperado. A migração inicializa linhas existentes com a hora do banco. Atualizar os workers em conjunto, pois versões antigas não renovam atividade. Uma partição de rede prolongada pode provocar expiração mesmo com o processo vivo. A recuperação não reexecuta ferramentas.

## 2026-12-16 — aprovações concorrentes

A reserva no PostgreSQL precede o envio à fila. O bloqueio termina antes da execução da ferramenta. Uma queda entre o commit e a fila pode deixar a ação sem execução, mas não concede repetição automática. A recuperação de runs interrompidos e uma nova solicitação explícita são necessárias nesse caso. A garantia cobre o orquestrador com PostgreSQL, não implementações sem armazenamento durável.

## 2026-12-16 — selecionar FileRead sem inferência

A primeira decisão custou 169,140 s para escolher uma ferramenta e um caminho já especificados. Para pedidos simples e inequívocos basta montar AgentToolAction localmente. Preservamos as verificações de segurança e o retorno ao modelo se a evidência não for suficiente. O ensaio mede o fluxo determinístico e não representa a velocidade do modelo.

## 2026-12-16 — conclusão por evidência de leitura

O agente pode concluir um pedido explícito de código quando a única leitura confirmada corresponde ao caminho absoluto, o arquivo continua com mesmo tamanho e horário de modificação e o plano não tem etapas pendentes. A correspondência é restrita a pedidos simples em português e inglês com FileRead e a um código de até 200 caracteres ASCII alfanuméricos, hífen ou sublinhado. A restrição evita interpretar frases ou conteúdo multilinha como códigos. A verificação final continua ativa e pode devolver o controle ao planejador.

## Fluxo de geração local

O marcador `done` do Ollama delimita o fim da resposta. O fechamento do transporte por si só não confirma conclusão. Rejeitar JSON inválido impede que fragmentos separados por dados perdidos sejam unidos como uma ação válida. O erro de formato omite o conteúdo recebido.

## 2026-12-15 — conclusão do plano

Preservar o marcador de checkpoint durante revisões evita que a omissão do campo pelo modelo remova uma condição de conclusão. O sucesso de outra ação é insuficiente. Etapas comuns permitem replanejamento. A sessão ainda aceita a carga inicial de uma etapa concluída por código confiável. O runner normaliza estados propostos pelo modelo antes da carga.

## 2026-12-15 — ciclo de vida da CLI

Vincular o cancelamento local ao host preserva Escape durante a inferência e permite gravar o resultado antes do descarte dos serviços. A entrada síncrona do console roda no pool para que o encerramento possa deixar de aguardá-la. Removemos o Hello inicial para evitar histórico sintético e inferência sem pedido.

## 2026-12-15 — indexação local

A busca em largura limita o custo de descoberta antes da leitura e favorece os registros de continuidade. O limite pode omitir documentos em árvores grandes. Ignorar links na enumeração reduz leituras externas acidentais, sem garantir isolamento contra alterações simultâneas do sistema de arquivos.

## 2026-12-15 — dois processos no mesmo PostgreSQL

Um advisory lock do PostgreSQL cobre o tratamento do esquema legado e a chamada de migrações do EF na mesma conexão. O bloco finally libera o lock mesmo após cancelamento. O bloqueio é por banco e afeta os processos que usam PostgresDatabaseInitializer.

A presença por escopo é gravada por INSERT ON CONFLICT com comparação de ChangedAt. A auditoria acompanha a gravação aceita na mesma instrução. Heartbeat atualiza apenas os horários do JSON se o instante for mais recente. A identidade legada continua com controle de versão otimista.

## 2026-12-15 — progresso e confirmação

O fluxo de eventos é uma janela de progresso. Escolhemos 512 eventos globais, 256 por assinatura de run e 256 por histórico de run, mantendo os 128 históricos concluídos mais recentes. São limites por quantidade e não por bytes. Leitores lentos perdem os eventos intermediários mais antigos, contabilizados em DroppedSubscriberEvents. A conclusão encerra a assinatura daquele run. A fila global conta descartes em DroppedGlobalEvents. Os consumidores que precisam do estado final consultam o store. Com persistência configurada, o worker publica conclusão após confirmar a gravação.

O reconciliador verifica objetivos Running com o mesmo usuário, objetivo e LastRunId de um job terminal após uma janela equivalente à duração da reserva. Preserva a versão otimista, ignora casos ambíguos e não reexecuta ações.

## 2026-12-15 — dependências Blazor

Atualizar os componentes do Nebula para 10.0.16 corrige as referências vulneráveis no grafo NuGet. Directory.Build.targets aplica a mesma versão apenas às referências 10.0.10 do projeto Corona/Corona, preservando o submódulo. Remover o ajuste quando o submódulo incorporar a atualização. A auditoria de pacotes não cobre o runtime instalado na máquina.

## 2026-12-15 — reservas e supervisão

O banco decide a renovação em um UPDATE condicionado a proprietário, estado e validade. Bloqueios de linha serializam transições. A recuperação usa SKIP LOCKED para voltar aos registros ocupados no ciclo seguinte. O store em memória usa o mesmo limite de validade sob o semáforo.

Leituras do histórico de runs usam AsNoTracking. Um contexto duradouro pode manter o primeiro estado observado mesmo quando a consulta volta ao banco. Limpar todo o contexto descartaria alterações de outros serviços no mesmo escopo.

Após erro de monitoramento, cancelar e registrar falha evita repetir automaticamente ações de efeitos desconhecidos. O log recebe a exceção e os identificadores. A mensagem persistida de falha de supervisão é genérica.
