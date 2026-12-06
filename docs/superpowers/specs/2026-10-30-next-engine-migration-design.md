# Migração do motor NEXT para a base RESET — design

## Objetivo

Transportar o comportamento útil do `NEXT-Optimizer` para o aplicativo WPF baseado em RESET, mantendo o visual RESET, a navegação unificada e um único fluxo confiável de preparação. A migração preserva a origem de cada ação, mas não carrega Tauri, React ou a arquitetura de comandos Rust para dentro do WPF.

## Princípio central

Cada ação precisa declarar: identificador de origem, risco, necessidade de administrador, necessidade de reinício, estado anterior, forma de aplicar, forma de verificar e forma de restaurar. Ações sem verificação ou rollback seguro não entram silenciosamente no botão principal.

## Camadas

1. **Catálogo:** classifica as ações do NEXT em padrão, opcional, manual, somente leitura ou excluída.
2. **Snapshot:** persiste o estado anterior antes da primeira escrita.
3. **Executor:** aplica uma ação por vez e interrompe a sequência na primeira falha.
4. **Verificação:** relê o Windows e só considera a ação concluída quando o resultado esperado é observado.
5. **Relatório:** grava o plano, ações aplicadas, ações ignoradas, falhas e evidência de restauração.
6. **Interface:** apresenta progresso e resultado sem expor comandos brutos ao usuário.

## Reutilização de motores existentes no RESET

- O diagnóstico de hardware e as recomendações locais do NEXT são somente leitura. No RESET, `SystemInfoCollector`, `SensorMonitor`, `BottleneckAnalyzer` e a Visão Geral já cobrem inventário, leituras locais e orientação de gargalo; manter uma segunda camada de diagnóstico seria redundante e arriscaria divergir das medições reais.
- A análise e controle individual de inicialização já existem em `StartupManager`. Essa tela continua separada do botão principal; qualquer ação automática futura precisa respeitar os itens controláveis e permitir reativação individual.
- Limpeza e DNS agora têm contratos próprios e ficam como ações opcionais fora do lote automático. Fechamento de processos do NEXT permanece excluído: o snapshot do motor não reabre documentos/estado de apps encerrados e não prova reversão da perda de trabalho.

## Classificação inicial

### Padrão no ciclo de sete dias

- Modo de Jogo completo: `AutoGameModeEnabled` e `AllowAutoGameMode`.
- Game DVR: `GameDVR_Enabled` e `AppCaptureEnabled`.
- Transparências.
- Animações de janela, barra e seleção do Explorer.
- Sombras do Explorer.
- Atraso artificial de inicialização do usuário.

Todas são de escopo do usuário, verificáveis e reversíveis. O snapshot é salvo antes de alterar o Registro.

### Opcionais no Modo de Jogo

- Plano Alto Desempenho.
- HAGS, com reinício e compatibilidade explícitos.
- Otimizações para jogos em janela.
- Aceleração do mouse.

### Manuais ou condicionais

- Limpeza com quarentena e DNS IPv4 com confirmação e snapshot; gerenciador de inicialização segue no RESET e fora do lote principal.
- DISM, reset de Winsock/IP e fechamento de processos permanecem fora do fluxo real até haver reversão e validação seguras.
- O seletor de DNS altera somente IPv4 em adaptadores ativos com gateway; o snapshot guarda endereços IPv4 estáticos ou lista vazia para estado automático, sem tocar IPv6. Nenhum provedor promete menor ping.
- Mudança de serviços somente após captura do modo anterior e verificação de que o serviço existe.
- Dependências gamer somente a partir de fonte oficial, hash e assinatura verificáveis.

### Reutilizados da base RESET, sem duplicação

- Inventário estático: `SystemInfoCollector`.
- Leituras ao vivo e análise explicável de gargalo: `SensorMonitor` e `BottleneckAnalyzer`.
- Análise e controle individual de inicialização: `StartupManager`, fora do lote automático principal.
- Preparação por perfil e sessão do jogo: `GameLauncher`/`GameProfile` continuam sendo a rota RESET para ajustes temporários relacionados ao jogo. Não importar o fechamento em lote do NEXT.

### Excluídas do botão principal

- Exclusões no Defender, desativação de Defender/UAC/Windows Update/VBS/HVCI, remoção de serviços, limpeza destrutiva, overclock e ajustes sem evidência.
- Tweaks de rede universais que podem piorar determinadas conexões não serão aplicados sem diagnóstico e consentimento específico.

## Compatibilidade com o fluxo atual

- `Preparar PC` continua somente coletando e persistindo evidência; não altera o Windows.
- Depois do reinício, `Aplicar e verificar` executa o lote padrão.
- Uma conclusão verificada libera o Modo de Jogo por sete dias.
- Durante os sete dias, os controles individuais permanecem disponíveis, mas um novo ciclo completo fica bloqueado.
- O modo teste usa o mesmo catálogo e a mesma animação, mas não chama captura, escrita, limpeza ou encerramento de processos.

## Critérios de aceite

- Nenhuma ação padrão sem rollback.
- Nenhuma conclusão sem releitura de verificação.
- Falha preserva o snapshot e informa exatamente em qual ação ocorreu.
- IDs do NEXT permanecem rastreáveis no catálogo e no relatório.
- Testes impedem ID duplicado, ação padrão de alto risco e ação padrão irreversível.
