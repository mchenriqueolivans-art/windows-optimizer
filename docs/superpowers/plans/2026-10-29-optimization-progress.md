# Continuidade da integração

Base: RESET integral, branch feature/reset-codebase. Fontes originais preservadas.

Implementado neste marco:
- Estado serializável de preparação, boot, conclusão e identificação do relatório verificado.
- Regra de sete dias exatos; datas futuras e ausência de relatório bloqueiam acesso.
- Reiniciar apenas o aplicativo não permite concluir a segunda etapa.
- Uma única entrada no sidebar abre `PageOptimize`: antes da conclusão aparece como `Otimizar`; com conclusão válida aparece como `Modo de Jogo`, sem página ou botão paralelo.
- Configurações isoladas em AppData/NexPerformance; nenhum segredo ou ajuste do RESET original é migrado.
- Testes de domínio: 12 cenários, executados com dotnet run --project NexPerformance.Tests.

Ainda necessário para o fluxo funcional completo:
1. Portar ações reais selecionadas do NEX para o executor, com snapshot anterior, verificação e relatório.
2. Conectar Preparar PC e Otimizar Tudo ao executor e obter identidade real do boot.
3. Só registrar Complete quando todas as ações obrigatórias forem verificadas e o relatório persistido.
4. Evoluir o botão `PREPARAR PARA JOGAR` para uma sessão temporária com recuperação após interrupção, aproveitando GameLauncher; a limpeza segura de memória e o fechamento autorizado já funcionam.
5. Validar o fluxo desktop sem executar otimizações no PC automaticamente durante testes.

O limpador de memória existente não conta como conclusão do fluxo NEX. Nenhum acesso foi concedido artificialmente.
