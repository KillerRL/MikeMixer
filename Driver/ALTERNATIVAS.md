# Alternativas ao MikeAudio sem Voicemeeter

Pesquisa em 15/12/2026 para Windows 11 x64 com Secure Boot ativo. Nenhum instalador foi executado. A verificação dos pacotes não mede latência nem garante que o driver carregará em todas as políticas de segurança.

## Opção recomendada para protótipo

Combinar [usbip-win2 0.9.8.1](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1) (BSD-2-Clause) com [usbip-audio](https://github.com/network-audio/usbip-audio) (MIT). A biblioteca em Rust emula dispositivos USB Audio Class 2.0 no próprio PC. O [servidor](https://github.com/network-audio/usbip-audio/blob/main/src/server.rs) escuta em 127.0.0.1. O driver USB/IP apresenta os dispositivos ao Windows, que inclui [usbaudio2.sys](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/usb-2-0-audio-drivers).

Criar dois dispositivos de reprodução (Main, Aux) e dois de captura (B1, B2), estéreo a 48 kHz. A ponte local recebe Main e Aux e fornece os sinais à mesa. Na direção inversa, recebe B1 e B2 da mesa para os microfones virtuais. Alternativamente, implementar quatro pares com filas locais e manter a interface WASAPI atual. VirtualAudio.cs hoje identifica Root\MikeMixerAudio e os nomes WaveIn/Out, portanto requer adaptação. Usar identidades persistentes, relógio compartilhado, filas limitadas e reconexão após suspensão. Testar com o áudio padrão preservado antes da migração.

O [teste do projeto](https://github.com/network-audio/usbip-audio/actions/runs/42325886355) passou no Windows com o mesmo pacote x64. Falta validar nesta máquina a estabilidade de quatro dispositivos simultâneos, latência de ponta a ponta, CPU, memória, isolamento com tons, gate do HyperX, retorno após reinício normal e compatibilidade com os demais dispositivos USB.

## Verificação dos pacotes

O SHA-256 do instalador USBip-0.9.8.1-x64.exe coincide com o publicado no GitHub e com o usado pelo [workflow da biblioteca](https://github.com/network-audio/usbip-audio/blob/main/.github/workflows/ci.yml). Extração estática sem executar o instalador. Os dois SYS e seus catálogos exibiram Microsoft Windows Hardware Compatibility Publisher. Os dois INF e os dois SYS passaram individualmente em SignTool verify /kp /c com o respectivo catálogo. O instalador externo tem assinatura da Cloudyne Systems. O usbaudio2.sys deste PC apresentou assinatura válida Microsoft Windows.

| Arquivo | SHA-256 |
| --- | --- |
| USBip-0.9.8.1-x64.exe | 38CAD6D4432B52D5BB9409D9AD03B72FDFFC4ADA4CD3A48FBECA1A2752A8518A |
| usbip2_filter.sys | B93A5FC3C23D56F9B49634742374E32F269E53F764CAA2D5FCB43E3259F7ECED |
| usbip2_ude.sys | ABD4FC43DCE40E027E4ACC884CBFE92433E026206F6565C5EE5284A39441169A |
| usbip2_filter.cat | F259D60BDB5AD9D7A976418BFC9156B788DFCEC9B67C8D05D036EB03FB18FFE1 |
| usbip2_ude.cat | 84DD6CC5985857ADF1514A9EE202210FF3EE1384C9BE40FD49D6810E23E25F3A |

## Outras opções avaliadas

- [Virtual Cables](https://github.com/tarekwasfy01/Virtual-Cables) usa Go e USB/IP, com até 32 pares. O autor alerta sobre erro de memória na dependência antiga. Avaliar o código separado do instalador e usar uma versão corrigida do USB/IP.
- [FxSound 14.1](https://github.com/fxsound2/fxsound-app/tree/main/Installer/Drivers/Version14/win10/x64) tem driver assinado pela Microsoft. O SYS passou e o INF passou após restaurar as quebras CRLF. A interface de captura está comentada no INF. Não atende a B1 e B2.
- [Virtual Audio Driver 25.7.14](https://github.com/VirtualDrivers/Virtual-Audio-Driver/releases/tag/25.7.14) usa SignPath Foundation. O pacote falhou na política de kernel local. [DeckX 1.0.17](https://github.com/DeckX-Development/DeckX-Virtual-Audio-Driver/releases/tag/v1.0.17) apresentou SYS fora do catálogo. [Scream 4.0](https://github.com/duncanthrax/scream/releases/tag/4.0) falhou com 0x800B0101.
- [Stream To Speaker](https://github.com/Mihonarium/StreamToSpeaker/blob/v0.2.2/LICENSE-BINARIES.md) restringe o binário assinado ao serviço do próprio projeto.
