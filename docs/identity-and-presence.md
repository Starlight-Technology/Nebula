# Identidade, preferencias e presenca

`NebulaIdentityManifest` guarda a identidade estavel editada pelo operador: nome,
proposito, biografia operacional, principios, limites, estilo, idioma,
preferencias estaveis e relacoes autorizadas. O manifesto tem `SchemaVersion`;
uma versao desconhecida e rejeitada para evitar que uma versao antiga sobrescreva
dados novos.

Preferencias aprendidas durante o uso continuam em `UserMemoryEntry`, separadas
por usuario. Estado momentaneo fica em `NebulaPresenceState`. Memoria
autobiografica de episodios ainda pertence a Fase 14 e nao e sintetizada a partir
desses tres modelos.
Os contratos tambem distinguem eventos de vida, objetivos delegados pelo
usuario, sugestoes do sistema e consentimentos com escopo. `NebulaObjectiveService`
persiste objetivos por ID estavel; uma repeticao com o mesmo ID devolve o
objetivo existente sem registrar evento de criacao duplicado. A UI de objetivos e
o agendamento pelo worker continuam em fases posteriores.

## Presenca operacional

Os estados `Idle`, `Thinking`, `Researching`, `Working`, `Resting`,
`WaitingForUser`, `Blocked` e `Offline` sao marcadores de processo. O worker de
execucao persiste `Idle` quando inicia, `Working` durante uma execucao, `Idle`
apos conclusao/cancelamento, `WaitingForUser` quando o turno aguarda aprovacao,
`Blocked` em falha/bloqueio e `Offline` ao encerrar o worker. A interface mostra o
estado e a razao registrados. Curiosidade, satisfacao, frustracao ou energia, se
forem apresentadas futuramente, serao variaveis simuladas de interface e nao
experiencias subjetivas.

## PostgreSQL e auditoria

`nebula_state` e uma linha global com manifesto e presenca JSONB. A coluna
`Version` e um token de concorrencia otimista: duas gravacoes baseadas em versoes
diferentes nao podem sobrescrever silenciosamente uma a outra. A migration cria
a linha inicial e `gen_random_uuid()` fornece o token inicial.

`nebula_state_audit` registra apenas tipo de mudanca, horario e origem; nao
armazena valores de identidade, preferencias, estado ou hashes derivados desses
dados. A trilha e limitada aos 500 eventos mais recentes. A exclusao de dados do
operador remove manifesto, presenca e preferencias aprendidas, mas mantem um
evento `OperatorDataErased` sem conteudo pessoal.

## Exportacao e importacao

Settings permite revisar a identidade, a presenca, preferencias aprendidas e
auditoria; editar e salvar o manifesto; exportar JSON; importar um JSON do mesmo
schema; e apagar os dados com confirmacao do operador. A importacao valida o
manifesto, o estado e todas as preferencias antes de gravar, reatribui as
preferencias ao usuario atualmente configurado e limita o arquivo a 1 MB e 200
preferencias. O JSON exibido na tela pode ser copiado para armazenamento
protegido pelo operador.

O teste `NebulaPostgresRestartIntegrationTest` e opt-in pela variavel
`NEBULA_TEST_POSTGRES_CONNECTION`. Ele aplica migrations, testa persistencia entre
contexts, auditoria e conflito de concorrencia contra um PostgreSQL real.
