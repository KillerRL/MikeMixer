<img src="MikeMixer.png" alt="MikeMixer" width="112" align="right">

# MikeMixer para Windows x64

[![Baixar MikeMixer para Windows](download-windows.svg)](https://github.com/KillerRL/MikeMixer/releases/download/0.1.0-experimental.4/MikeMixer-0.1.0-experimental.4-win-x64-Setup.exe)

**0.1.0-experimental.4** · 104 MB · USBIP-Win2 incluído · [Notas da versão e SHA-256](https://github.com/KillerRL/MikeMixer/releases/tag/0.1.0-experimental.4)

Mesa de áudio para separar o som de aplicativos, combinar microfones e enviar cada fonte para alto-falantes, fones, cabos virtuais ou gravações WAV. Inclui cinco entradas, cinco saídas, EQ paramétrico com quatro perfis por canal e modo WASAPI exclusivo.

## Licença e marca

O código próprio do MikeMixer está disponível sob a [licença MIT](LICENSE). O nome **MikeMixer** e o logotipo ficam fora da licença do código. Consulte a [política de uso da marca](MARCA.md) ao distribuir uma versão modificada.

Os componentes de terceiros mantêm suas licenças e avisos originais, incluindo [NAudio](NAudio-LICENSE.txt), [USBIP-Audio](UsbBridge/USBIP-Audio-LICENSE.txt) e o [driver experimental](Driver/LICENSE.md).

## Instalação experimental

Esta prévia é destinada a testes locais. O modo sem cabos dispensa drivers adicionais. O modo USB usa identificadores de teste compartilhados, pode conflitar com outros protótipos e ainda não está pronto para uso em produção. O driver MikeAudio em `Driver/` é um projeto separado e não é instalado pelo pacote.

O instalador por usuário inclui o .NET Desktop 8 x64. A partir da experimental.3, o instalador completo inclui o [USBIP-Win2 x64 0.9.8.1](https://github.com/vadimgrn/usbip-win2/releases/tag/v.0.9.8.1) sob [licença BSD](USBIP-Win2-LICENSE.txt). Se ausente, o cliente é instalado com autorização de administrador. Reinicie o Windows antes de usar os cabos. O componente é compartilhado e continua instalado se você remover o MikeMixer. Escolha **Somente a mesa** para dispensar o driver. A experimental.2 ainda exige a instalação separada. A versão experimental usa identificadores USB de protótipo e não tem assinatura digital.

Antes de trocar de instalação, desative a inicialização automática pelo menu, encerre a mesa e faça uma cópia de %LOCALAPPDATA%\MikeMixer. As instalações compartilham as configurações. Reative a inicialização na cópia que pretende usar. O desinstalador preserva os perfis.

Para gerar o instalador, use `build.cmd setup` com as ferramentas de compilação do projeto e Inno Setup 6 instalado. O resultado fica em `release`.

## Versão portátil

Abra **MikeMixer.exe** na pasta extraída. Requer .NET Desktop Runtime 8 x64. O modo de captura por processo usa o Windows build 20348 ou superior. A mesa ativa as rotas da última sessão automaticamente. O argumento antigo `--start` continua aceito. Para usar os cabos, instale o cliente [USBIP-Win2 x64](https://github.com/vadimgrn/usbip-win2/releases) (testado com 0.9.8.1). O Windows pode selecionar automaticamente um dispositivo novo ao conectar ou remover cabos. Confira os padrões de áudio e comunicação.

## Inicialização e bandeja

No **Menu** da mesa ou da bandeja, **Salvar preferências gerais** exporta a cena, as rotas, os quatro perfis de EQ de cada canal e as opções de inicialização e bandeja para um arquivo `.mikemixer`. **Carregar preferências gerais** pede confirmação e guarda a configuração anterior em `%LOCALAPPDATA%\MikeMixer\Antes-de-carregar.mikemixer`. Pare a gravação antes de carregar. Fontes por processo precisam ser selecionadas novamente. Arquivos de áudio, drivers e dispositivos padrão do Windows não fazem parte do backup.

O botão **Menu** na mesa e o clique direito no ícone da bandeja abrem os mesmos controles. O duplo clique no ícone ou a execução normal de MikeMixer.exe mostra a janela existente.

- **Iniciar com o Windows** cria ou remove o atalho MikeMixer.lnk na pasta Inicializar do usuário atual. Ao ativar, o padrão é iniciar oculto.
- **Iniciar na bandeja ao entrar no Windows** alterna o atalho entre `--tray` e `--start`. A mixagem funciona nos dois modos.
- **Manter na bandeja ao fechar a janela** faz o X ocultar a mesa sem interromper o áudio. Essa opção é independente da inicialização e vem desativada.
- **Encerrar MikeMixer** salva a sessão e desliga os cabos. Para mover a instalação, desative a inicialização antes de mover e reative no novo local.

## Cabos USB locais

O MikeMixer inicia MikeUsb.exe, que usa [USBIP-Audio](https://github.com/network-audio/usbip-audio) em 127.0.0.1 com porta dinâmica. O auxiliar conecta quatro pares estéreo USB Audio Class 2 de 48 kHz e 24 bits e solicita a remoção das suas portas ao sair. Mantenha a mesa em execução, inclusive minimizada. Use **Mudo** para silenciar um canal. Troque fontes e destinos diretamente. **Atualizar (F5)** procura dispositivos e tenta reabrir canais indisponíveis sem reiniciar os demais. Encerrar remove os cabos e pode mudar os dispositivos padrão. Os números de série são estáveis. O VID/PID de teste 1209/0001 é para protótipo local. Obtenha IDs próprios para distribuição.

1. Direcione o áudio dos programas para Alto-falantes (MikeMixer Main USB) ou Aux. Selecione Main e Aux nas entradas da mesa. A captura usa loopback WASAPI antes da transferência USB. Direcione A1 aos alto-falantes físicos.
2. Selecione o HyperX em uma entrada e marque B1. Na saída B1 escolha MikeMixer / B1. Nos programas de voz escolha Microfone (MikeMixer B1 USB). B2 é independente. Evite enviar o microfone para A1 se não quiser retorno.
3. Salve uma cena nova. Cenas USB usam nomes lógicos e não dependem dos identificadores dos dispositivos virtuais. Para importar uma cena do driver experimental, selecione novamente os cabos e guarde o original. Os dispositivos físicos continuam identificados pelo Windows.

Para trabalhar sem o auxiliar, retire MikeUsb.exe da pasta com a mesa fechada. O driver experimental MikeAudio é opcional e continua separado.

## Fones e saídas físicas

O botão **3 ms** em A1, A2 ou A3 solicita WASAPI exclusivo a 48 kHz estéreo PCM de 16 bits. Verde indica modo exclusivo ativo. Laranja indica que a solicitação falhou. O MikeMixer tenta usar o modo compartilhado nesse caso. Clique novamente para voltar ao compartilhado. A escolha é salva na cena e se desativa ao trocar o dispositivo. Para preservar os controles de volume e mudo, o modo exclusivo requer suporte de hardware para ambos.

Durante o uso exclusivo, envie o áudio dos programas para Main ou Aux. Outros programas podem perder acesso direto aos fones. A abertura usa 170 ms de silêncio para estabilizar o dispositivo. Os 3 ms são o período de entrega ao driver. O transporte Bluetooth e o processamento do fone acrescentam atraso. O modo de jogo do fone é independente desse controle.

## Volume do Windows e dos dispositivos

Com **Volume do Windows** ligado (verde), o volume e as teclas do Windows controlam tudo o que sai em A1, A2 e A3, sem mexer no volume dos dispositivos. A saída padrão do Windows precisa ser um cabo MikeMixer, como o Main. Se não for, o botão fica laranja e nada muda. O MikeMixer mantém em 100% os outros cabos usados como entrada. B1, B2 e as gravações WAV não recebem essa redução nas outras fontes. A escolha é salva na cena.

As barras azuis em A1, A2 e A3 mostram e ajustam o volume do próprio dispositivo. Cada fone mantém o seu. Microfones também têm a barra. Clique na porcentagem para silenciar ou reativar. Com **Volume do Windows** desligado, cada cabo de entrada volta a mostrar o próprio volume.

## CPU cheia

Com a CPU acima de 35%, o MikeMixer baixa um nível a prioridade dos programas em segundo plano que usam meio núcleo ou mais, para os cabos USB não perderem o ritmo. O programa em uso na tela, o OBS, o Windows Explorer e os programas que estão tocando som não são alterados. A prioridade volta ao normal quando o programa fica leve por cinco segundos ou vai para a frente, ou ao fechar o MikeMixer. Programas executados como administrador não podem ser ajustados.

## Latência dos cabos virtuais

A mesa tenta abrir apenas a reprodução dos cabos B1 e B2 em WASAPI exclusivo, com eventos a cada 3 ms (144 quadros). A captura continua compartilhada para os aplicativos de voz. Se outra aplicação já usa a reprodução ou o Windows impede o acesso exclusivo, a mesa tenta o modo compartilhado. O rodapé soma as saídas físicas e virtuais que usam 3 ms. O seletor de buffer vale para as rotas compartilhadas. Os 3 ms indicam o período solicitado ao dispositivo e não a latência total.

Para reduzir processamento adicional na captura, nas propriedades de entrada de cada microfone virtual MikeMixer USB do Windows, desative **Aprimoramentos de áudio**. A configuração é por dispositivo e pode ser revertida no mesmo painel. Isso preserva os efeitos e o equalizador internos do MikeMixer. Mantenha o HyperX e os alto-falantes físicos com seus ajustes habituais.

## Separar áudio em menos de um minuto

1. Abra os programas e comece a reproduzir áudio. Clique em **Atualizar** e selecione **App** em cada entrada. Use a sessão que reproduz o som ou o processo pai. Navegadores podem agrupar várias abas.
2. Ative **A1** na primeira entrada e **A2** na segunda. Selecione dois dispositivos diferentes nas linhas de saída, ou escolha **Gravar WAV** nas duas para gerar arquivos independentes.
3. Para uma terceira mistura, ative **B1** nas duas entradas e escolha um destino para B1. O mesmo sinal pode alimentar várias saídas.
4. Para ajustar a voz, abra **EQ / Dinâmica**. Experimente um passa-altas a 75 Hz com Q 0,7 na primeira banda. Use as demais em modo Pico. Se o medidor chegar ao vermelho, reduza o ganho. Clique duas vezes no controle de volume para voltar a 0 dB.
5. Com uma saída WAV selecionada, clique em **Gravar WAV** e escolha a pasta. Use **Finalizar WAV** para encerrar a gravação. A troca de cena também encerra a gravação. Minimizar envia a mesa à bandeja. Encerrar salva a sessão em %LOCALAPPDATA%\MikeMixer e encerra o áudio. Reescolha os aplicativos após reabrir uma cena para evitar associar um identificador de processo reutilizado ao programa errado.

**Evite eco.** A captura App copia a árvore do processo. A reprodução original continua. Para ouvir apenas a versão processada, use **Mixer do Windows** para direcionar o áudio original para uma saída sem monitoramento. Selecione seus fones como destino no MikeMixer. Mudo e Solo atuam na cópia. A opção **Som** captura o dispositivo inteiro. Não monitore um microfone em caixas próximas a ele.

## Supressão de ruído no código local

Em **EQ / Dinâmica**, na parte inferior de cada entrada, escolha **Desligada**, **RNNoise** ou **DeepFilterNet 3**. Os dois modelos rodam localmente, em mono. As cenas antigas continuam usando a configuração anterior.

- **RNNoise** acrescenta cerca de 20 ms. O modo forte opcional acrescenta mais 11 ms.
- **DeepFilterNet 3** acrescenta cerca de 40 ms. Comece em 85% e reduza a intensidade se a voz perder detalhes. A 0%, o sinal continua mono e alinhado ao atraso do modelo. Selecione **Desligada** para remover esse atraso. A 100%, o modelo aplica a redução completa que estima para cada trecho.

O RNNoise cobre o carregamento do DeepFilterNet e assume em caso de falha. Confira o estado ao lado do seletor. Para comparar, mantenha o mesmo ganho, gate e EQ. Os filtros podem preservar falas da TV e de outras pessoas.

## Perfis de EQ

Cada entrada e saída tem quatro perfis na janela **EQ / Dinâmica**. Ajuste a curva, clique em **Salvar em…** e escolha **1**, **2**, **3** ou **4**. Para substituir uma curva diferente já salva, confirme a troca. Os perfis ficam na sessão e são incluídos ao salvar uma cena.

Clique em um número salvo para aplicar as seis bandas. Verde indica a curva em uso, azul indica outro perfil disponível e cinza indica um espaço vazio. **Desfazer** recupera a curva anterior à troca. O ganho do canal, o estado do EQ, a dinâmica e as rotas são preservados.

## Copiar a curva de EQ

Abra **EQ / Dinâmica** em qualquer entrada ou saída. Clique em **Copiar curva** (Ctrl+Shift+C) e depois em **Colar curva** (Ctrl+Shift+V) no EQ de destino. As janelas podem ficar abertas ao mesmo tempo. A cópia permanece disponível até copiar outra curva ou encerrar o MikeMixer. A área de transferência do Windows fica intacta.

A colagem substitui apenas as seis bandas, incluindo tipo de filtro, frequência, ganho e Q. O EQ de destino mantém seu estado ligado ou desligado. **Desfazer** recupera a curva anterior à última colagem ou ao último uso de **Zerar EQ** enquanto a janela estiver aberta.

## Motor e controles

- Cinco fontes e cinco destinos estéreo a 48 kHz. Arquivos de áudio tocam uma vez ao selecionar a fonte ou abrir a cena. A gravação usa WAV PCM 16 bits, um arquivo por saída. Encerre antes de 4 GiB por arquivo (aproximadamente seis horas).
- Cada entrada e saída tem seis filtros independentes, curva de resposta, ganho de pico de ±18 dB, Q de 0,1 a 24, balanço, mono, gate e compressor 4:1. Comp. define o limiar negativo em dB. O valor zero desliga o compressor. O gate permite ajustar limiar, atenuação, ataque, espera e retorno. O filtro do detector reduz graves apenas na detecção e o valor zero desativa o filtro. A saída limita amostras a ±1.
- Comece com 20 ms e experimente 10 ms. Use 40 ou 80 ms se houver estalos. O período real depende do Windows e do dispositivo. O contador de descartes indica transbordamentos das filas internas. Ele não mede falhas do driver nem todos os cortes de áudio. Dispositivos com relógios diferentes podem perder sincronismo.
- A1 a B2 identificam misturas locais. O botão Cabos oferece uma configuração inicial dos quatro pares.

## Desenvolvimento

Execute build.cmd com Visual Studio Build Tools 2022, MSVC x64, Windows SDK 26100, .NET SDK 8 e Rust estável x64 com Cargo (MSVC). O resultado fica em dist. O motor usa NAudio 2.2.1 (ver NAudio-LICENSE.txt) e um auxiliar C++ de captura WASAPI por processo.

Execute MikeMixer.exe --test em uma pasta gravável para gerar test.log e desk.png. A rotina gera arquivos temporários, usa a saída padrão com um sinal de amplitude 0,00001 por cerca de meio segundo, verifica o pico de captura. Não grava o áudio real do computador em disco. O teste de CPU usa cinco leitores WAV e um destino com volume zerado durante quatro segundos, sem a janela da mesa. É uma amostra curta e não representa monitoramento físico de ida e volta.

Com a mesa fechada, reserve os cabos para os testes e suspenda chamadas. Execute em uma pasta gravável.

- `MikeMixer.exe --test-cables` injeta quatro tons, verifica separação e testa Main → B1 e Aux → B2. Consulte cables.log.
- `MikeMixer.exe --bench` gera 24 pulsos por caso em Aux e compara buffers solicitados de 20 e 10 ms. latency.log registra tempos entre callbacks WASAPI em ms. O caso tap mede a chegada à entrada da mesa por loopback. direct mede o par USB em modo compartilhado. exclusive usa a reprodução exclusiva de 3 ms no mesmo par e mantém a captura compartilhada. routed inclui a mesa desde Aux em modo compartilhado até a captura de B2. O campo fast conta as saídas exclusivas da mesa. Após os pulsos de cada caso routed, o teste também verifica se há trechos de silêncio de pelo menos 1 ms em seis segundos de tom contínuo. O teste detecta sinal residual após 35 ms e conta transbordamentos de filas. Não mede o percurso acústico nem a latência física do microfone.
