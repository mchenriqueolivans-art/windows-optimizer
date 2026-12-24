# Otimização e acompanhamento de abertura do jogo

O botão principal consulta a presença de SSD (MediaType 4) e o estado das notificações TRIM do NTFS pelo fsutil. Só altera o estado NTFS de 1 para 0 se estiver desativado. É uma configuração do sistema de arquivos, sem ação em ReFS. A leitura não mede o desempenho do dispositivo.

Com Steam instalada, grava GPUAccelWebViewsV3 como DWORD 0 em HKCU\Software\Valve\Steam. A alteração destina-se à próxima abertura da Steam. O cliente pode ignorar ou sobrescrever a preferência. O HIDRA verifica o valor gravado, sem reiniciar o cliente à força. Os dois ajustes usam o diário e o Desfazer do Perfil, inclusive para um valor de registro antes ausente.

O Modo de Jogo reconhece auxiliares Node empacotados e CMD que só hospeda esses auxiliares de ChatGPT ou Claude. Exige vínculo com o aplicativo em segundo plano, mesma sessão e usuário, hora de criação conhecida e ausência de servidor TCP e console visível. Não encerra CMD ou Node por nome.

Depois do relatório, a janela e a bandeja somem. Durante 60 segundos, o HIDRA acompanha a abertura do jogo e observa janelas. Após detectar o jogo, faz até 30 medições de CPU do PC, encerrando a amostragem após três leituras seguidas abaixo de 40%. O prazo de observação continua. No fim refaz o plano e tenta uma única vez fechar novas instâncias elegíveis de apps que fechou antes. Preserva processos observados com janela. As verificações periódicas podem perder janelas breves. O HIDRA então encerra sem instalar um serviço. Enquanto monitora, permanece visível no Gerenciador de Tarefas.

Validação local com adaptadores simulados. Antes da distribuição, verificar em máquina de teste a preferência após reabrir a Steam, restauração, relançamento de apps e encerramento com jogo aberto.
