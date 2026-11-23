# Modo de teste da otimização — design

## Intenção

Permitir que o usuário percorra e avalie visualmente todo o fluxo `Otimizar → Modo de Jogo` sem reiniciar o computador e sem alterar Windows, Registro, memória ou processos.

## Decisão

O modo teste será uma sessão exclusivamente em memória, ativada por um interruptor visível na própria página. Preparar e concluir serão simulações imediatas; o estado real persistido em `AppSettings` não será lido como concluído nem sobrescrito. Desativar o modo teste ou fechar o aplicativo elimina a simulação.

## Segurança e comportamento

- Nenhuma configuração, relatório real ou backup é gravado durante a simulação.
- `Preparar PC` não executa diagnóstico mutável e libera a etapa 2 sem reinício.
- `Aplicar e verificar` apenas troca a apresentação para `Modo de Jogo`.
- Interruptores mudam somente o estado visual e nunca chamam `Tweak.Write`.
- `Preparar para jogar` não limpa memória e não fecha programas.
- Ao sair do teste, os interruptores são relidos do Windows e a página retorna ao estado real.
- As duas etapas exibem a mesma transição visual do produto real, mas com texto explícito de simulação.

## Experiência visual

Ao clicar em `Preparar PC` ou `Aplicar e verificar`, a página apresenta uma sequência preto, branco e prata com órbitas concêntricas, progresso contínuo e quatro verificações: sistema, rede, jogos e segurança. A animação é construída em WPF, não é um vídeo, e continua responsiva em diferentes dimensões.

No estado `Modo de Jogo`, a página oferece `Voltar à visão geral` sem desfazer a otimização. A navegação lateral permanece unificada: `Otimizar` muda de nome para `Modo de Jogo` enquanto o ciclo estiver válido.

## Validade e repetição

- Uma conclusão real libera o Modo de Jogo por exatamente sete dias.
- Durante esse intervalo, um novo ciclo real não pode ser iniciado, inclusive se o usuário restaurar ajustes individuais.
- Ao completar sete dias, a mesma aba volta automaticamente às etapas `Preparar PC` e `Aplicar e verificar`.
- O modo teste não cria, estende nem reduz essa validade.

## Abordagens consideradas

1. Alterar temporariamente `settings.json`: rejeitada porque poderia confundir simulação com evidência real.
2. Criar uma cópia separada da página: rejeitada porque duplicaria XAML e poderia divergir do produto.
3. Sobrepor uma sessão volátil ao fluxo real: escolhida porque usa exatamente a mesma interface e mantém isolamento completo.

## Não objetivos

O modo teste não mede desempenho, não concede validade real de sete dias e não comprova que uma otimização foi executada.

## Build de avaliação visual

`app.test.manifest` permite gerar uma build específica de prévia com `asInvoker`, evitando solicitar administrador para uma sessão que, por contrato, não escreve no Windows. A build normal continua usando `app.manifest` com `requireAdministrator`, necessário para sensores de baixo nível e ações reais. O manifesto de teste nunca é usado no pacote real por padrão.
