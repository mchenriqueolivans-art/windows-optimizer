# NEX Performance - desenho da fundacao

## Intencao

Criar um novo aplicativo Windows que use o RESET EXPLODE como referencia principal de interface e telemetria, mas organize as funcoes escolhidas do NEX Optimizer em um produto menor, honesto e seguro para jogadores.

## Objetivos do primeiro marco

- Criar um projeto independente, sem alterar os dois repositorios de origem.
- Entregar uma interface navegavel com Visao geral, Otimizar, Modo de jogo, Anti-Cheat e Defender.
- Mostrar apenas metricas locais realmente coletadas.
- Registrar desde o inicio as regras de seguranca, reversibilidade e validacao.
- Deixar o aplicativo compilado e aberto para avaliacao visual.

## Nao objetivos deste marco

- Nao executar ainda a otimizacao completa do Windows.
- Nao prometer ganho de FPS.
- Nao implementar overclock, undervolt ou limpeza agressiva.
- Nao definir a funcao exclusiva do Defender antes da explicacao do usuario.
- Nao migrar credenciais, backend ou dados do NEX Optimizer.

## Abordagens consideradas

1. Continuar diretamente no RESET EXPLODE. E mais rapido, mas carrega muitas abas e funcoes que o novo produto nao precisa.
2. Continuar diretamente no NEX Optimizer. Preserva o fluxo existente, mas perde a base desktop e a leitura de hardware mais madura do RESET.
3. Criar um aplicativo WPF independente e migrar somente componentes aprovados. Exige uma fundacao inicial, mas oferece isolamento, clareza e controle de risco.

Foi escolhida a terceira abordagem. O novo app usa WPF e .NET 8, a mesma familia tecnica do RESET, permitindo reaproveitamento seletivo sem herdar toda a complexidade do projeto original.

## Estrutura funcional

### Visao geral

Apresenta CPU, RAM, disco, tempo ligado e estado da otimizacao. O painel nao exibe estimativas de FPS. Recomenda apenas acoes que possam ser explicadas a partir de leituras locais.

### Otimizar

Sera o fluxo obrigatorio periodico. Uma execucao valida tera diagnostico, plano de mudancas, confirmacao, aplicacao, verificacao e registro. A validade sera de sete dias.

### Modo de jogo

Sera uma sessao temporaria. Quando liberado, fecha somente programas autorizados, aplica configuracoes temporarias e restaura tudo ao final. Enquanto a otimizacao estiver vencida, a tela explica como renovar a validade.

### Anti-Cheat

Sera uma tela de leitura. Mostrara fatos como TPM, Secure Boot, assinatura de drivers e disponibilidade de servicos, sem alterar protecoes do Windows.

### Defender

Permanece como modulo reservado, com texto explicito de que a funcao sera definida posteriormente pelo proprietario do produto.

## Seguranca e confianca

Metricas indisponiveis serao identificadas como tal. Toda mudanca persistente guardara o valor original. Nenhum modulo desativara protecoes de seguranca para aumentar desempenho. O aplicativo distinguira configuracao aplicada, verificacao concluida e ganho medido.

## Criterios de aceitacao do primeiro marco

- O projeto compila em Windows com .NET 8.
- A janela abre com o novo nome e sem depender dos projetos de origem em tempo de execucao.
- A navegacao entre as cinco areas funciona.
- Visao geral atualiza RAM, CPU, disco e tempo ligado com dados locais.
- Modulos incompletos sao apresentados como roadmap, nao como funcoes prontas.

