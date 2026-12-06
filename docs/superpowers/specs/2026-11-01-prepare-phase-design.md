# Fase 1 real de Preparar PC

## Intenção

Fazer o botão real Preparar PC executar trabalho útil antes do reinício, em vez de apenas ler seis estados e abrir a etapa 2. O usuário pediu o fluxo em duas fases do NEXT, sem perder a proteção de rollback e sem enfraquecer o Windows.

## Abordagens consideradas

- Manter a fase 1 somente de leitura: simples, mas não corresponde ao botão Preparar PC do NEXT.
- Copiar a fila QuickPrepare inteira: oferece mais paridade, mas mistura DNS, DISM, serviços, dependências, limpeza e processos com semânticas de reversão diferentes e gates ainda incompletos.
- Aplicar a base segura já transacional do RESET: seis ações idempotentes já revisadas, com snapshot por ação, releitura e rollback. Essa é a escolha desta etapa; outras engines continuam manuais ou somente leitura até terem contrato de reversão próprio.

## Comportamento

- Em modo real, a fase 1 pede confirmação, anima e aplica o lote padrão de seis ações usando `OptimizationTransaction` e snapshots persistentes.
- Só registra `PreparedAtUtc`, `PreparationBootId` e `PreparationSnapshotId` após todas as ações e verificações passarem.
- Se o salvamento da trava falhar depois da aplicação, roda uma transação compensatória que restaura exatamente os estados capturados antes da fase 1 e verifica a restauração.
- A fase 2 só é liberada após detectar outro boot e validar que o snapshot de preparação ainda existe, está concluído e contém ações verificadas.
- O Modo de Teste continua apenas simulando os dois botões e nunca chama engines reais nem grava a trava de produção.
- O lote é idempotente: a fase 2 reaplica a base depois do reinício e só então inicia a janela de sete dias.

## Fora de escopo nesta fase

Não executar automaticamente limpeza de arquivos, desativação de inicialização, alteração DNS/rede, serviços, hibernação, DISM, instalação de dependências ou fechamento de processos. As ferramentas manuais já integradas permanecem disponíveis separadamente; cada uma requer a própria prova de rollback antes de entrar no fluxo automático.

## Validação

Harness deve usar estado em memória e diretório temporário, cobrindo sucesso, falha de ação, falha de persistência do gate, falha de compensação e snapshot ausente/incompleto. Nenhum teste escreve no Registro, reinicia o PC ou altera a rede. Build WPF e prévia em `--test-mode` continuam gates antes de concluir.
