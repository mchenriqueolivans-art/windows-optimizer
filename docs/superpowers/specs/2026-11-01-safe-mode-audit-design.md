# Auditoria da guarda segura do NEXT

## Intenção

Classificar `safe_mode::force_dry_run` no inventário de migração para que o catálogo não deixe um módulo declarado pelo NEXT sem disposição. A classificação também precisa explicar a diferença entre a guarda global do NEXT e a prévia segura que o RESET oferece nos fluxos NEX portados.

## Abordagens consideradas

- Omitir `safe_mode` por ser infraestrutura: rejeitada porque deixa a cobertura dos módulos incompleta.
- Portar a chave de build `HERMES_SAFE_TEST_MODE` como dry-run global: rejeitada porque alteraria a semântica do lançamento normal e não é necessária para a prévia volátil do RESET.
- Classificar a guarda como `ReusedFromReset`, limitada aos handlers NEX com bloqueio explícito em Modo Teste, e registrar que isso não é um interceptador global: escolhida por cobrir o comportamento de prévia usado pelo produto sem sugerir que todo o RESET está em dry-run.

## Escopo e restrições

- Adicionar a origem `safe_mode::force_dry_run` ao catálogo e à cobertura por módulo.
- Manter o Modo Teste volátil e sem mutações; não alterar a execução normal nem a chave de build do NEXT.
- Não tocar nos repositórios de referência nem modificar o Windows.

## Verificação

Um teste de catálogo deve falhar se o módulo `safe_mode` não tiver uma única disposição `ReusedFromReset`. Rodar a suíte completa, o build WPF de prévia e `git diff --check`. A revisão real de mutações continua dependendo de Windows descartável.
