# Integracao do shell RESET com modulos NEX

## Intencao

Usar o codigo e a interface completos do RESET EXPLODE como produto principal. O NEX Optimizer deixa de ser uma interface concorrente e passa a fornecer fluxos e funcoes adicionais dentro da navegacao do RESET.

## Decisoes

- A Visao geral, os cards, os graficos, a telemetria e o tema do RESET permanecem.
- As paginas existentes continuam disponiveis durante a migracao; nada funcional sera removido antes de existir uma decisao equivalente.
- Quatro entradas de produto ficam em primeiro nivel: Otimizar, Modo de Jogo, Anti-Cheat e Defender.
- Otimizar reutiliza imediatamente a pagina `PageOptimize` do RESET.
- Modo de Jogo, Anti-Cheat e Defender ganham paginas no mesmo design system; as duas primeiras receberao logica real em marcos seguintes e Defender fica reservado ate a definicao do usuario.
- O grupo RESET JOGOS mantem Biblioteca, Gargalo e Overlay; FPS estimado sera removido em um marco proprio porque hoje apresenta resultados enganosos para hardware nao reconhecido.
- Benchmark, Stress e OC permanecem em Diagnosticos avancados, fora do fluxo principal.

## Criterios deste marco

- A sidebar mostra as quatro novas entradas sem perder acesso as paginas existentes.
- Cada entrada abre uma pagina valida e coerente com o visual do RESET.
- A pagina Otimizar continua executando o codigo existente do RESET.
- O build termina sem erros e a versao correta e aberta em primeiro plano.

