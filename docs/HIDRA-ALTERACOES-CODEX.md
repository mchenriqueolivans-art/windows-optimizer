# HIDRA — resumo para continuidade

## Versão de referência

- Repositório: mchenriqueolivans-art/windows-optimizer
- Branch: hidra-optimizer
- Código de referência: e2c2bae31f6020b83b71afb20ad5548d50d8044f
- Atualização ampla: f96c9b1
- Aplicativo C# WPF, .NET 8

## Onde encontrar as mudanças

### Otimização e interface
A página Otimização reúne o fluxo principal em um botão, com acompanhamento contínuo de progresso, tela de conclusão e reinício. A interface recebeu identidade escura e verde, animações e seletor de DNS. A seção de peças recomendadas foi removida. Os ajustes usam registro de alterações e podem ser desfeitos pelo perfil.

Arquivos principais: MainWindow.xaml, MainWindow.Workflow.cs, MainWindow.OptimizationAnimation.cs, OptimizationCompleteWindow.xaml, TweakCatalog.cs, ChangeJournal.cs.

### Modo de Jogo
O fluxo identifica aplicativos elegíveis, solicita fechamento e aplica o prazo compartilhado de até 12 segundos. Após o prazo, pode encerrar à força aplicativos elegíveis, inclusive com trabalho não salvo. A prévia avisa o usuário. O jogo selecionado e os processos essenciais são preservados.

O acompanhamento dura 60 segundos e pode tentar fechar novamente aplicativos elegíveis que reabram. A prioridade é preservada em PCs com poucos recursos. Tempo real é reduzido para Alta quando permitido pelo Windows. A janela do HIDRA desaparece durante o acompanhamento e o processo encerra ao final.

Arquivos principais: GameModePlanner.cs, GameModeExecutor.cs, GameModeWindows.cs, GamePriority.cs, GamePickerWindow.cs, MainWindow.GameMode.cs.

### Diagnóstico
Inclui leituras de hardware, configurações de jogos e medição de uso de CPU, memória e atividade de drivers durante uma sessão. Resultados dependem dos dados disponíveis no Windows. Ajustes avançados possuem controles e explicações próprias.

Arquivos principais: MainWindow.PlayDiagnostics.cs, PlayDiagnostics.cs, MainWindow.Mpo.cs, PcDiagnostics.cs.

### Inicialização, manutenção e dispositivos
A inicialização apresenta programas e informações de processos em segundo plano. A manutenção permite agendamento. Os testes incluem áudio estéreo, microfone, teclado e rede, com orientações passo a passo para dispositivos.

Arquivos principais: MainWindow.Startup.cs, BackgroundInventory.cs, MainWindow.Maintenance.cs, MainWindow.Devices.cs, AudioTest.cs, StereoOutput.cs.

## Validação registrada

No último envio, a compilação Release passou sem erros ou avisos e a suíte registrou 1.427 verificações aprovadas. O fechamento foi testado com simulações. Isso não comprova ganhos de FPS em todos os computadores.

## Continuidade

Consulte os diffs de f96c9b1 e e2c2bae para detalhes. Confira a branch antes de editar e preserve as mudanças existentes. Documentos de planos antigos podem descrever versões anteriores. Para estado atual, confira o código da branch e os commits acima.
