# Otimizador + Modo de Jogo — desenho

Data: 22 Nov 2026. Estado: rascunho para aprovação do dono.

## REGRA PRINCIPAL (definida pelo dono em 22 Nov 2026)

Na primeira vez que o app roda num PC, ele faz uma **leitura global da máquina e das configurações** — tudo que é preciso, 100% — e guarda. Quando o app for **desinstalado** ou a **assinatura acabar**, **toda configuração é desfeita automaticamente**.

Como cumprir (proposta minha, a confirmar):

- **Fotografia inicial** = o valor original de tudo que o app sabe alterar (cada chave, serviço, plano de energia, DNS, inicialização, pagefile, BCD), mais a ficha do PC. Guardada em pasta protegida, com cópia.
- **Nenhum ajuste entra no app sem ter como voltar.** O que não tem volta (apagar arquivos, remover apps do Windows) ou fica de fora, ou é guardado antes (quarentena, cópia dos logs).
- **Desinstalar:** o desinstalador restaura primeiro e só depois remove.
- **Assinatura vencida:** sem aviso prévio dentro do app (decisão do dono: isso fica explicado no site e no vídeo; aviso em todo lugar polui). Ao vencer, restaura sozinho na próxima abertura ou inicialização. A única informação na tela é o estado, quando a pessoa abrir o app: assinatura vencida e como renovar.
- **Não atropelar o usuário:** só volta o que ainda está com o valor que o app colocou. Se a pessoa mudou algo à mão depois, fica como ela deixou.
- **Restauração sempre conferida** e registrada, com relatório do que voltou e do que não pôde voltar.

Em aberto: o que acontece se a pessoa apagar a pasta do app sem desinstalar, e o prazo de tolerância quando o PC está sem internet para checar a assinatura.

### Configurar conta (pedido do dono, 22 Nov 2026)

No rodapé do menu, o quadro CPU/GPU dá lugar a **CONFIGURAR CONTA**, com: e-mail, nome da conta, login do Discord, pagamento (cartão, Pix, histórico de pagamentos) e um **botão vermelho Desinstalar** — o dono vai detalhar esse botão.

Proposta minha: o app **não guarda número de cartão**. Mostra só o estado da assinatura, a forma de pagamento mascarada e o histórico vindos do provedor (Mercado Pago), e abre o provedor para trocar cartão ou pagar com Pix. Sem o quadro CPU/GPU, a leitura de sensores a cada segundo pode ser desligada.

## SEGURANÇA E CRIPTOGRAFIA (pedido do dono, 23 Nov 2026 — foco principal depois da entrega)

O dono pediu: caça a bugs, melhorias visuais e, como foco principal, segurança, incluindo criptografia. Como cumprir:

- **Diário protegido:** pasta só de administrador/SYSTEM; conteúdo cifrado (AES-256-GCM) com chave da máquina guardada pelo DPAPI; assinatura HMAC para detectar adulteração; o restaurador só escreve alvos de uma lista permitida. Motivo: o restaurador roda como administrador, então um diário editável viraria porta para elevar privilégio.
- **Comprovante da assinatura:** assinatura digital ECDSA verificada offline (falsificar a data não funciona).
- **Dados da conta** (e-mail, nome, sessão do Discord): cifrados por usuário com DPAPI; nunca número de cartão.
- **Rede** (quando houver servidor): só HTTPS, com fixação de certificado do servidor da BLACK HOLE.
- **App elevado:** executáveis sempre por caminho absoluto, nada gravado em pasta comum e executado como administrador, sem chaves de API no código.
- **Executável assinado digitalmente** (certificado de assinatura de código) — evita o alerta do SmartScreen e prova que o arquivo não foi alterado.
- **Depois de juntar as frentes:** auditoria completa de bugs e segurança, com correção dos itens críticos e importantes, e revisão adversarial independente.

## META (definida pelo dono em 22 Nov 2026)

Toda a área de Otimização será refeita.

1. **Visual de vidro**, bonito e atrativo (mesma linguagem do site: vidro sobre preto e roxo).
2. **Facilidade total: dois botões** de otimização, mais o Modo de Jogo.
3. **Bloqueio em sequência** — os botões ficam na tela, travados quando não é a vez deles:
   - começo: **1 liberado**, 2 travado, Modo de Jogo travado;
   - depois do 1 (e do reinício): **1 trava**, **2 libera**;
   - depois do 2 (e do reinício): **1 e 2 travados**, só o **Modo de Jogo** pode ser usado.
4. **Animação caprichada** nos botões 1 e 2 enquanto rodam.
5. **Animação básica**, só de carregamento, no Modo de Jogo.

Isto substitui a decisão anterior de esconder os botões fora da vez: agora eles aparecem travados (cadeado), para a pessoa ver o caminho inteiro. Interpretação minha do "bloqueio de botões"; confirmar com o dono.

**Sai da tela** (dono, mesmo dia): o cartão "LIMPEZA REVERSÍVEL" (mover à quarentena, restaurar snapshot, lista suspensa). O painel novo não tem cartões de ferramenta soltos. Proposta minha: o motor de limpeza por quarentena continua e roda dentro do botão 1, sem interface própria; o mesmo vale para o cartão de DNS.

Não muda: reinício entre as etapas com "Adiar 10 minutos", Modo de Jogo uma vez por inicialização, novo ciclo após 7 dias, tudo com desfazer.

## Para que serve

Um otimizador de Windows para quem joga, em que a pessoa não faz trabalho manual: clica uma vez e o app decide o resto. É o primeiro módulo de um app maior (Otimizador + Treino de Mira agora; Call depois).

Sucesso: a pessoa instala, clica em otimizar, joga melhor, e consegue voltar tudo ao que era com um clique.

## Decisões do dono (22 Nov 2026)

- Base: este projeto (NEX-Performance), mantendo o visual do Reset.
- Aproveitar o motor que já existe aqui e as ideias observadas no P3ninha (relatório em `C:\Users\Henrique\Videos\Black-Hole-Cup\analise-p3ninha\RELATORIO.md`).
- Nada manual: sem listas para o usuário marcar.
- Trazer também os seis comportamentos agressivos do P3ninha (abaixo).
- Windows Update: bloqueado até o usuário religar, sem prazo.
- Reinício: aviso com botão "Adiar 10 minutos".
- Modo de Jogo "meio a meio": congela o que tem valor, fecha o que só pesa.
- A regra antiga do `AGENTS.md` que proibia mexer no Windows Update foi liberada pelo dono para estes itens.

## Fora do escopo

- Login com Discord, Treino de Mira e Call (outros módulos, depois).
- Desligar Defender, UAC, Secure Boot ou anti-cheat: ninguém pediu e continua proibido.
- Copiar código, nome, telas ou textos do P3ninha.

## Caminhos considerados

1. **Este projeto como base (escolhido).** Reaproveita snapshot, rollback, modo de teste, biblioteca de jogos e o visual do Reset.
2. Casca nova em Tauri, como o NEXT-Optimizer. Visual mais livre, mas desfaz a migração já feita.
3. Dois programas com um lançador. Rápido, mas não é um app só.

## Parte 1 — Fluxo de três botões (decidido pelo dono)

Sem níveis. Um botão por vez na tela:

1. **Botão 1 — Preparar o PC.** Ao terminar, pede o reinício. O botão 2 aparece bloqueado até o PC reiniciar.
2. **Depois do reinício, o botão 1 some.** Fica só o **Botão 2 — Otimizar**. Ao terminar, pede outro reinício.
3. **Depois do segundo reinício, fica só o botão Modo de Jogo.**
4. **Modo de Jogo: uma vez por inicialização.** Depois de usado, fica bloqueado até o PC ser reiniciado.

O projeto já tem a trava entre as etapas por inicialização diferente (`OptimizationLifecycle`), então isto é ajuste do que existe. Os seis itens abaixo entram dentro dos botões 1 e 2, não num nível separado.

| Item | Como entra |
|---|---|
| Windows Update | Bloqueia até o usuário religar. Botão "Religar" sempre visível e lembrete discreto de que está desligado. |
| Logs de eventos | Apaga, depois de salvar uma cópia em pasta do app. |
| Avisos do firewall e Defender | Silencia só os avisos; a proteção continua ligada. |
| Pagefile | Tamanho fixo calculado pela RAM. Nunca remove. |
| Reinício | Aviso com "Reiniciar agora", "Adiar 10 minutos" e "Depois". Não aparece com jogo aberto. |
| bcdedit | Só ajustes conhecidos, com o valor anterior gravado. |

Toda ação, nos dois níveis, passa pela transação que já existe: guarda o valor antigo, aplica, confere, e desfaz se falhar. "Restaurar originais" desfaz tudo.

## Parte 2 — Modo de Jogo

Uma sessão temporária: começa quando o jogo escolhido abre e se desfaz sozinha quando ele fecha, inclusive depois de queda de energia ou travamento.

O app classifica cada programa aberto:

| Grupo | Exemplos | Ação |
|---|---|---|
| Intocável | Jogo escolhido, launcher e anti-cheat dele, navegador principal, Discord em call, OBS em live ou gravando | Nada |
| Congela | Discord fora de call, OBS parado, editores, Office, Spotify, mensageiros | Suspende; retoma ao sair |
| Fecha | Outros jogos, launchers de outras lojas, atualizadores, apps de fundo sem janela | Pede fechamento normal; força só se não responder |

Critério: se a pessoa perderia algo, congela; se não, fecha.

Pedido do dono (22 Nov 2026): o Modo de Jogo também tira do caminho **ferramentas de programação e máquinas virtuais** — Node.js, Python, WSL e "PC virtual" em geral.

| Tipo | Ação proposta |
|---|---|
| WSL | `wsl --shutdown` (desligamento limpo; libera a RAM do `vmmem`, que congelar não libera) |
| Hyper-V, VirtualBox, VMware, emuladores Android | Pedir o desligamento/salvar estado da máquina; nunca matar o processo |
| Node.js, Python, Java e similares | Fecha os que não têm janela; os que têm terminal aberto, congela |
| Docker Desktop | Para o serviço e desliga a máquina dele |

Nunca tocar em processos Node/Python que pertençam ao jogo escolhido, ao launcher dele ou ao próprio app.

**Simplificação decidida pelo dono (22 Nov 2026):** como o Modo de Jogo só ativa uma vez por inicialização, ele roda com o PC recém-reiniciado, quando quase nada importante está aberto. Então a regra geral passa a ser **fechar**, não congelar. Congelar e devolver sai do escopo inicial.

- Fechamento sempre pelo pedido normal primeiro; forçar só o que não responder.
- As exceções continuam: jogo escolhido e seu launcher/anti-cheat, navegador principal, Discord em call, OBS em live ou gravando.
- Ressalva minha: "uma vez por inicialização" não garante que seja logo após ligar. Se houver programa com janela e trabalho não salvo, ele recebe o pedido de fechar e pode mostrar "deseja salvar?"; o app não força esse.

Regras:

- Não mexe no processo do jogo (anti-cheat bloqueia e pode punir).
- Com pouca RAM livre, sobe o rigor sozinho e fecha mais, poupando o que tem trabalho aberto.
- Junto com a sessão: plano de energia, avisos silenciados, memória liberada. Tudo registrado para desfazer.
- Entrada: automática ao detectar o jogo abrindo, com botão para forçar. Proposta minha, a confirmar.

## O que precisa ser construído

- Vigia de fundo que detecta o jogo abrindo e fechando (hoje só funciona para jogo lançado pelo app).
- Detecção de Riot, Battle.net, EA e Xbox na biblioteca (hoje: Steam, Epic, GOG, Ubisoft).
- Suspender e retomar processos (não existe).
- Detectar Discord em call e OBS em live.
- Descobrir o navegador padrão do Windows.
- Registro da sessão em disco para restaurar após interrupção, no molde do `GamePreferenceRestoreService`.
- Migrar os ~38 ajustes "não migrados" do catálogo, cada um com captura e restauração.
- Os seis itens do nível Extremo.
- Aviso de reinício com adiar.
- Tema preto e roxo sobre o visual do Reset.

## Parte 3 — Menu enxuto (pedido do dono, 22 Nov 2026)

- **Uma página "Meu PC"** no lugar de Sistema, Sensores, Placa de vídeo, Discos, Energia e Rede: cartões com o essencial, detalhes ao clicar.
- **Sensores deixam de ser ao vivo.** Viram uma análise que roda e para, uma vez por dia (ou algo do gênero), com botão para refazer.
- **Sair do menu:** FPS estimado, Gargalo, Overlay, Benchmark, Stress test e Overclock.
- **Biblioteca:** o dono também pediu para remover do menu. A leitura dos jogos instalados continua no código, porque o Modo de Jogo precisa dela para a pessoa escolher o jogo.

Decisões seguintes do dono, no mesmo dia:

- Remover de vez (código incluído) FPS estimado, Gargalo, Overlay, Benchmark, Stress test e Overclock. Da Biblioteca sai só a tela; o motor que encontra jogos e o processo do jogo fica para o Modo de Jogo.
- Em RESET FERRAMENTAS fica **só Inicialização**. Saem Instalar apps, Drivers e Integração.
- A checagem de drivers de chipset e rede pode entrar depois dentro do botão Preparar, antes do bloqueio do Windows Update (proposta minha, não confirmada).
- RESET MAKER (portas COM, drivers seriais): removo junto por não ter relação com jogos — escolha minha, o dono não respondeu.
- Página Defender (vazia): fica até o dono decidir.

Menu alvo: Visão geral · Otimizar/Modo de Jogo · Anti-Cheat · Meu PC · Inicialização.

### Relatório exportável (o dono quer isto funcionando)

- O botão EXPORTAR RELATÓRIO da página Meu PC precisa funcionar. Já funciona fora do modo de teste (gera HTML ou JSON); no modo de teste aparece cinza porque a página fica bloqueada.
- **Formato TXT** (pedido do dono): texto simples e organizado, para a pessoa baixar e colar na IA dela ou mandar para o suporte. Sem números de série. Passa a ser o formato padrão do botão.
- A fazer: tirar do relatório as seções das funções removidas (benchmark, sensores ao vivo), pôr a marca BLACK HOLE e incluir o que o otimizador aplicou, com o antes e o depois de cada ajuste.
- Regra do dono para toda a interface: o que a pessoa não pode usar agora não aparece (sem poluição visual).

## Parte 4 — Marca (pedido do dono, 22 Nov 2026)

- Trocar a logo e o nome "RESET EXPLODE" do topo pela **logo da BLACK HOLE (versão branca) com o nome ao lado**.
- Nome exibido: **BLACK HOLE** (decidido pelo dono), com o nome da tela ao lado, como o Reset já faz.
- Arquivos da logo no projeto do site: `C:\Users\Henrique\Videos\Black-Hole-Cup\WinnersCup-Avancado\web\images\icone-blackhole-192.png` e `-64.png` (branca, fundo transparente) e `C:\Users\Henrique\Videos\Black-Hole-Cup\Backups\logo\logo-guilda-blackhole.png` (1254 px, branca sobre preto).
- Depois, a mesma logo como ícone do app (janela, barra de tarefas, instalador).
- O dono autorizou **redesenhar a logo do zero** se a original não ficar boa em tamanho pequeno: o ícone precisa aparecer grande e destacado na barra de tarefas. Manter a mesma ideia (buraco negro com anel), em traço mais grosso.
- A função "limpar portas COM" não entra no botão 2: sem ganho para jogos (avaliação minha, aceita pelo dono ao pedir a remoção do RESET MAKER).
- O aviso de copyright do ResetExplode (licença MIT) continua no `LICENSE` e numa tela "Sobre".

## Riscos

- **Nada aqui rodou num Windows real ainda.** Antes de entregar, cada ação precisa de teste em máquina virtual ou Windows Sandbox.
- Suspender o programa errado pode travar algo que o jogo usa (overlay, driver de áudio, software de periférico). Começar com lista conservadora.
- Bloqueio do Windows Update sem prazo deixa o PC sem correções; o lembrete precisa ser visível.
- `bcdedit` errado impede o Windows de iniciar.
- 44 arquivos alterados sem commit neste repositório: salvar um commit antes de começar.

## Em aberto para o dono

1. ~~Dois níveis ou um botão?~~ Respondido: fluxo de três botões, sem níveis.
2. ~~Modo de Jogo sozinho ou no clique?~~ Respondido: no clique, uma vez por inicialização.
O dono mandou iniciar em 22 Nov 2026 sem responder os três abaixo. Ficam como escolhas minhas, fáceis de trocar depois:

3. Aviso de reinício ignorado: **nunca reinicia sozinho**; o aviso volta a cada 10 minutos.
4. Botões 1 e 2: **voltam após 7 dias**, como o código já faz.
5. Modo de Jogo: a sessão **continua valendo se o jogo escolhido for reaberto** na mesma inicialização; encerrada a sessão, só reiniciando.
