# MikeAudio • protótipo x64 sem assinatura

Driver de áudio virtual WaveRT, PortCls e KMDF 1.33 para Windows 11 x64 a partir da build 22621. Um dispositivo Root\MikeMixerAudio publica quatro pares de reprodução e captura. Cada par transporta PCM estéreo de 16 bits a 48 kHz por uma fila independente com capacidade de 40 ms. A fila descarta os quadros mais antigos em caso de excesso e a captura completa lacunas com silêncio. A capacidade não é uma medição de latência.

| Aplicativo de origem | Reprodução | Captura | Destino |
| --- | --- | --- | --- |
| Jogo | Main Playback | Main Capture | Entrada 4 |
| Conversa | Aux Playback | Aux Capture | Entrada 5 |
| Mesa B1 | B1 Playback | B1 Capture | Discord |
| Mesa B2 | B2 Playback | B2 Capture | OBS |

No Windows, escolha as saídas de cada aplicativo no mixer de volume. No MikeMixer, clique em Atualizar e Cabos. Selecione fones em A1. Envie a entrada do microfone para B1 e as fontes da transmissão para B2. Evite devolver a conversa ao próprio chat.

## Estado de validação

O pacote de desenvolvimento contém SYS, INF e CAT sem assinatura. Em 14/12/2026 o driver carregou em uma sessão com verificação de assinatura temporariamente desabilitada. Os quatro pares e as rotas Main para B1 e Aux para B2 passaram no teste com tons. Após uma inicialização normal, o Windows pode impedir o carregamento. A verificação estática do INF, a geração do catálogo e o teste das filas em modo usuário não garantem estabilidade, detecção dos nomes, compatibilidade com suspensão, ausência de cortes ou latência real. Valide a substituição antes de desativar a configuração anterior.

## Compilação e homologação

1. Use VS 2022 Build Tools x64 com SDK 26100. Na raiz execute `pwsh -File Driver/Build.ps1`. O script baixa o WDK 26100.6584 para obj, executa o teste das filas, compila e roda InfVerif /w e Inf2Cat. Os arquivos ficam em obj/package. O teste usa a implementação da fila com trava de modo usuário.
2. Antes da distribuição, valide em ambiente Windows de teste isolado com Driver Verifier e os testes de áudio HLK. Planeje recuperação da VM antes de carregar código de kernel experimental. Siga o [processo de assinatura da Microsoft](https://learn.microsoft.com/windows-hardware/drivers/install/driver-signing). O catálogo local é apenas uma entrada do processo de desenvolvimento.
3. Para um pacote já assinado e verificado, o script Install-Signed.ps1 recebe -Package com a pasta devolvida contendo INF, SYS e CAT. Ele usa o SignTool do SDK e o DevCon do WDK extraído pela compilação. Precisa de administrador. Não há instalação automática, reinicialização ou alteração das políticas do Windows.
4. Se os nomes estiverem repetidos após instalar, execute `obj\label.exe` para identificar os oito dispositivos do MikeAudio no Windows. A mesa identifica o cabo pela interface Wave. Na máquina de teste, com as rotas de monitoramento desligadas, execute `MikeMixer.exe --test-cables`. Ele exige os oito endpoints, toca quatro tons simultâneos por 1,5 s e mede a presença da frequência esperada frente às outras três. Em seguida testa Main para B1 e Aux para B2 pelo motor da mesa durante 1,5 s. Consulte cables.log. Código 2 indica pares ausentes, 1 falha e 0 sucesso. Depois valide gravação, latência física, reinício dos fluxos, remoção, suspensão e retomada.
5. Para remover a instância, use o Gerenciador de Dispositivos em Controladores de som, vídeo e jogos e desinstale apenas MikeMixer Virtual Audio.

## Origem

Adaptação de [JannesP/AudioMirror](https://github.com/JannesP/AudioMirror/tree/a9618d1ab4114e3e35e8e50ae804a4205315d1f2), MIT, derivado de [Microsoft Sysvad](https://github.com/microsoft/Windows-driver-samples/tree/main/audio/sysvad). A base original é experimental. Licença em LICENSE.md. Foram modificados o ciclo de vida dos fluxos, as filas, o registro das interfaces, os descritores de formato, a alocação de memória e o processo de compilação.
