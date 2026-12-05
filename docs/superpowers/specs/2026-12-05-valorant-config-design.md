# VALORANT: otimização pela configuração do jogo (desenho curto)

5 Dez 2026. O dono pediu ("a do valorant é interessante / vale a pena colocar sim") e escolheu começar pela **Fase 1** (pulou o teste manual da Fase 0).

## Por quê
A alavanca de FPS mais forte em PC fraco (placa integrada, notebook) é o gráfico do próprio jogo, não o Windows. Mas o Hermes só pode prometer o que mede, e ele não mede FPS.

## Fases
| Fase | O que faz | Estado |
|---|---|---|
| 0 | Teste manual: editar `sg.*` com o jogo fechado, abrir, conferir o menu e o arquivo | **cancelada** (dono, 5 Dez) |
| 1 | Diagnóstico **só lê**: trava de FPS abaixo da tela, VSync ligado, arquivo somente leitura, níveis de gráfico da conta ativa | **entregue na 1.0.8** |
| 2 | CORRIGIR com backup por chave (novo ChangeKind), jogo fechado, Desfazer próprio | **cancelada** (dono, 5 Dez) |
| 3 | Bloom/distorção/vinheta (RiotUserSettings), tirar a trava com "sim", outros jogos | cancelada junto |

**Decisão do dono (5 Dez 2026):** "mexer diretamente nos gráficos do jogo não é necessário; aquele arquivo que te mandei já é o suficiente". O Hermes não edita arquivo do VALORANT; fica só a leitura da Fase 1.

## Fase 1 — decisões
- **Conta certa:** `Config\WindowsClient\RiotLocalMachine.ini` → `LastKnownUser`; pasta `<uuid>-<região>` com `WindowsClient\GameUserSettings.ini`. Sem LastKnownUser: a conta com o arquivo gravado por último. Neste PC são 2 contas; a ativa (d0067dcf) não é a do arquivo que o dono mostrou (91e10577).
- **Trava de FPS:** `RiotUserSettings.ini` `EAresBoolSettingName::LimitFramerateAlways=True` + `EAresFloatSettingName::MaxFramerateAlways`. Só vira achado quando a tela é lida e a trava fica abaixo da taxa da tela. Sem número: nada (não inventa padrão). Não desconta da nota (pode ser de propósito: calor, bateria).
- **VSync:** `bUseVSync=True` em `[/Script/ShooterGame.ShooterGameUserSettings]` → achado com passo a passo. Não desconta da nota.
- **Gráficos:** só **informa** os níveis `sg.*` (0 baixo, 1 médio, 2+ alto). Não diz "acima do mínimo": o "Baixo" do menu pode gravar 1 em vários grupos (o arquivo do dono, "já otimizado", tem quase tudo em 1). Isso só a Fase 0 responde.
- Arquivo somente leitura: aviso próprio (fora da nota, "se foi de propósito, pode deixar"), para o texto não ser cortado na lista "conferido".
- Gráficos como "-info": ícone de informação no app e INFO com bolinha cinza no relatório (nunca o OK verde).
- Leitura barata: refeita sempre, fora do cache de 24 h do Diagnóstico (como a inicialização).
- Nada grava em pasta do VALORANT. Nenhum processo da Riot é tocado.

## Fora do escopo (Fase 1)
Escrever arquivo, Modo de Jogo, RiotUserSettings além da trava, resolução/monitor, outros jogos.
