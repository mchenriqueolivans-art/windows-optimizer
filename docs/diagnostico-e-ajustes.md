# Diagnóstico e ajustes do HIDRA

Otimizar tenta desativar a pré-inicialização do Edge para a conta atual quando encontra o navegador. Uma política explícita que exige a pré-inicialização é preservada. O serviço AUEPLauncher do programa de experiência AMD só entra quando caminho, fabricante e tipo de serviço correspondem. A mudança de inicialização vale após reiniciar. Os valores entram no diário do Desfazer.

O Modo de Jogo verifica novamente ao fim de um minuto os auxiliares identificados antes do encerramento do assistente. Preserva processos com outra identidade, janela, porta de escuta ou vínculos protegidos.

## Diagnóstico

O botão de correção compara as preferências de Modo de Jogo e captura. O botão de reaplicação verifica o histórico da conta para opções de jogo, gravação, barra de jogo, pré-inicialização do Edge, efeitos visuais, sugestões e ID de publicidade. Uma divergência não prova autoria de outro otimizador ou do Windows Update. A correção exige confirmação. Uma nova otimização também aplica os valores do catálogo.

A lista de ajustes mostra apenas ações que o HIDRA pode executar. Avisos com instruções manuais ficam fora da lista.

Sem acesso aos eventos ETW, o teste tenta medir o percentual de CPU em DPC e interrupções e a taxa de DPCs enfileirados. Esses contadores não identificam o driver nem medem a duração individual.

Com acesso ao ETW, o relatório identifica o driver do pico de DPC e de ISR quando possível. Conta chamadas de pelo menos 1 ms e lista até três drivers recorrentes de cada tipo. O corte serve para contar ocorrências e não indica falha.

Se a reaplicação em lote falhar, o HIDRA tenta reverter na ordem inversa as mudanças ainda reconhecidas. Se uma reversão falhar, o registro continua disponível para o Desfazer.

O teste de 30 segundos usa eventos ETW de DPC e ISR, zonas térmicas do Windows e amostras de CPU e memória residente por nome de processo na sessão. Sem acesso ou sem suporte, a medição aparece como indisponível. Não mede FPS. Os resultados ficam na janela.

## Controles manuais

- Inicialização rápida exige hibernação disponível. A preferência entra em vigor após desligar e ligar.
- Compressão de memória usa o provedor do Windows MMAgent. Exige privilégios administrativos.
- Economia de rede e EEE usam opções binárias existentes no adaptador. Reinicie para o driver recarregar os valores. Na ausência de suspensão do adaptador, o Wi-Fi compatível usa o plano ativo na tomada.
- Suspensão de USB altera o plano ativo na tomada. Uma nova otimização pode reaplicar o padrão do catálogo.
- Os cinco controles registram o original e verificam a leitura após gravar. Use a mesma chave para alternar ou o Desfazer para voltar aos originais.
- O BitLocker é uma ação separada com confirmação. Descriptografia não faz parte do Desfazer. O relato de FPS é individual.
- Planejamento futuro do HIDRA Security, ainda bloqueado, prevê reativação do BitLocker ao habilitar a proteção, com confirmação de compatibilidade e de guarda da chave de recuperação. Não há reativação automática nesta versão.
- Os atalhos de segurança abrem instruções e telas do Windows. Não escrevem no firmware. Antes de alterações de firmware, confira a chave de recuperação.
