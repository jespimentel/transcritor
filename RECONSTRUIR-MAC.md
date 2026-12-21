# Transcritor para Mac: como construir

Guia para criar no macOS um programa equivalente ao Transcritor do Windows. Complementa o [RECONSTRUIR.md](RECONSTRUIR.md), que explica o que o programa faz, as regras de divisão das falas e as armadilhas já resolvidas.

**Situação:** nada daqui foi compilado ou testado num Mac. O documento foi escrito no Windows, com base na documentação da Apple, em relatos de outros desenvolvedores e no que aprendemos na versão original. O que ainda é hipótese está marcado como **a confirmar**.

**Alvo:** Mac com chip Apple (M1 ou mais novo), macOS 14.4 ou mais novo, para uso próprio.

## Como começar

1. No Mac, baixe o repositório e abra o Claude Code na pasta dele.
2. Envie:

> Leia o RECONSTRUIR.md e o RECONSTRUIR-MAC.md inteiros. Construa a versão para Mac na pasta `mac/`, sem alterar a versão do Windows, seguindo a ordem da seção "Etapas". Comece verificando o chip, a memória, a versão do macOS e as ferramentas instaladas, e me avise se algo mudar as decisões do documento. A etapa 1 decide se o projeto é viável: não escreva a interface antes de ela passar com uma chamada real do Teams. Ao fim de cada etapa, mostre os resultados das verificações e corrija neste documento o que se revelar diferente. Avise antes de tocar som ou gravar o microfone, e apague as gravações de teste. Pare quando precisar que eu autorize uma permissão ou faça uma chamada.

Se for registrar versões no Git, configure antes o nome e o e-mail **neste Mac**. A configuração feita no Windows não vem junto com o repositório.

## Decisões

| Decisão | Motivo |
|---|---|
| Swift, com ícone na barra de menus | Acesso direto às funções de áudio e de sistema da Apple. |
| Core Audio taps para o som da reunião | Grava só o som dos aplicativos escolhidos e pede uma permissão menor que a de gravação de tela. |
| whisper.cpp 1.9.6, compilado no Mac | É a mesma versão usada no Windows, traz o detector de voz Silero e usa a placa de vídeo (Metal) nos chips Apple. |
| Mesmos modelos do Windows | Permite comparar os resultados. Os endereços e hashes estão no RECONSTRUIR.md. |
| Swift Package e um script que monta o `.app` | Pode dispensar o Xcode completo; bastariam as ferramentas de linha de comando e o CMake (a confirmar). |

**Alternativa de captura:** se os taps não funcionarem com o Teams, testar o ScreenCaptureKit. Um desenvolvedor relata que ele captura o Teams sem problemas, mas exige a permissão de gravação de tela.

## O que muda em relação ao Windows

| No Windows | No Mac |
|---|---|
| Captura por processo ou pela saída de som | `CATapDescription` + `AudioHardwareCreateProcessTap` + dispositivo agregado privado |
| Quem está usando o microfone | Lista de processos do Core Audio: `kAudioHardwarePropertyProcessObjectList` e `kAudioProcessPropertyIsRunningInput` |
| Bandeja | `NSStatusItem`, com `LSUIElement` para não aparecer no Dock |
| Impedir a suspensão | `ProcessInfo.beginActivity` com `.idleSystemSleepDisabled` |
| Suspender e retomar | `NSWorkspace.willSleepNotification` e `didWakeNotification` |
| Iniciar com o sistema | `SMAppService.mainApp` |
| `%USERPROFILE%\Transcricoes` | `~/Transcricoes` |
| `%LOCALAPPDATA%\Transcritor` | `~/Library/Application Support/Transcritor` |
| DLLs do Visual C++ | Não se aplica |

Devem ficar **iguais**: o formato do `.txt` e dos WAV, a estrutura das pastas, as regras de divisão das falas, a limpeza do texto e a revisão. Assim, uma gravação feita num sistema pode ser revisada no outro.

## Armadilhas

### 1. Sem permissão, o Mac entrega silêncio e nenhum erro
É a versão da Apple para o problema que tivemos com o Teams. Todas as funções informam sucesso, os dados chegam no ritmo certo, mas só com zeros ([relato detalhado](https://dev.to/nickdelv/2000-buffers-of-nothing-3i8)).

- A chave `NSAudioCaptureUsageDescription` precisa estar **no Info.plist final**. Segundo o relato, o Xcode ignora essa chave quando ela é definida nas configurações do projeto. Conferir com `plutil -p Transcritor.app/Contents/Info.plist`.
- `NSMicrophoneUsageDescription` também é necessária.
- O pedido de permissão só aparece em `AudioDeviceStart`, não ao criar o tap.
- Não há função pública para consultar essa permissão. Por isso, o programa deve verificar se os dados são diferentes de zero e avisar quando não forem.

### 2. Não confundir vazamento com captura
O autor do mesmo relato achou que a captura funcionava, mas era o microfone ouvindo os alto-falantes. **Todo teste de `[Outros]` deve ser feito com fone ou com o som do Mac no mudo**, conferindo as duas trilhas em separado.

### 3. A permissão pertence ao aplicativo que a pediu
Executado pelo Terminal, o programa pode usar a permissão do Terminal. Testar sempre o `.app`, aberto pelo Finder ou com `open`.

O macOS também pode pedir tudo de novo a cada compilação, se a assinatura mudar (a confirmar). Usar sempre o mesmo certificado, que pode ser o gratuito de desenvolvimento.

### 4. O tap sozinho não entrega áudio
Ele precisa estar dentro de um dispositivo agregado, que deve ser privado para não aparecer no sistema. A sequência é: criar o tap, criar o agregado com o tap, `AudioDeviceCreateIOProcIDWithBlock` e `AudioDeviceStart`. Ao parar, destruir tudo na ordem inversa. O projeto [AudioCap](https://github.com/insidegui/AudioCap) mostra cada passo.

### 5. Quem toca o som pode não ser o aplicativo principal
Navegadores e o Teams usam processos auxiliares. Incluir no tap todos os processos de áudio do aplicativo e atualizar a lista durante a reunião, porque eles podem surgir depois.

Identificadores prováveis, **a confirmar** com a lista de processos durante uma chamada:

| Aplicativo | Identificador |
|---|---|
| Teams | `com.microsoft.teams2` e auxiliares |
| Edge | `com.microsoft.edgemac` e auxiliares |
| Chrome | `com.google.Chrome` e auxiliares |
| Safari | `com.apple.Safari`; o som pode sair por `com.apple.WebKit.GPU` |

### 6. O silêncio pode aparecer no meio da gravação
Há [relato no fórum da Apple](https://developer.apple.com/forums/thread/825780) de um tap que passa a entregar zeros com som tocando; a saída foi destruir e recriar o tap **e** o agregado. Se o aplicativo estiver tocando som e chegarem só zeros por alguns segundos, recriar os dois.

### 7. Formato e relógio
O tap entrega o formato do dispositivo, geralmente 48 kHz em ponto flutuante. Ler `kAudioTapPropertyFormat` e converter para 16 kHz mono com `AVAudioConverter`, fora da função que recebe o áudio, que não pode alocar memória nem gravar em disco.

Usar o horário de cada pacote para alinhar as trilhas. Atenção: `mach_absolute_time` não avança enquanto o Mac dorme, ao contrário do relógio usado no Windows. Tratar a suspensão pelas notificações do sistema.

### 8. Fone Bluetooth
Abrir o microfone de um AirPods costuma mudar o fone para o modo de chamada e pode trocar o dispositivo no meio da preparação. Observar as mudanças de dispositivo padrão e recriar a captura.

### 9. As que valem também aqui
- **Zerar o detector de voz** com `whisper_vad_reset_state` logo depois de criá-lo. No Windows, a falta disso deixava transcrições vazias, sem erro.
- **Limitar o contexto** com `audio_ctx`, na mesma fórmula do RECONSTRUIR.md. Medir de novo, porque o ganho na placa de vídeo pode ser diferente.
- **Limpar textos inventados**, completar a trilha com silêncio e observar só o aplicativo da reunião para detectar o fim dela.

## Etapas

### 1. Viabilidade (decide o projeto)
Criar um `.app` mínimo, sem interface, com as duas chaves de permissão.

1. **Ambiente:** `sw_vers`, `sysctl -n machdep.cpu.brand_string`, `sysctl -n hw.memsize`, `xcode-select -p`, `cmake --version`. Se o macOS for anterior ao 14.4, atualizar antes ou usar o ScreenCaptureKit.
2. **Motor:** compilar o whisper.cpp na versão `v1.9.6` com `cmake -B build -DCMAKE_BUILD_TYPE=Release`. O Metal já vem ligado no Mac. Baixar os três modelos e conferir os hashes.
3. **Velocidade:** repetir a medição do RECONSTRUIR.md com o `small-q8_0` e o `large-v3-turbo-q5_0`, um por vez, anotando tempo, memória e erros.
4. **Captura:** gravar um programa comum, depois o Teams instalado e o Teams no navegador, em chamadas reais, de fone.

**Escolha do modelo ao vivo:** usar o turbo se ele ficar abaixo de cerca de 0,4 s por segundo de áudio e a memória comportar. Caso contrário, ficar com o `small` e deixar o turbo para a revisão. Num M1 com 8 GB, medir com o Teams aberto.

**Passa se:** a trilha `[Outros]` tiver som na chamada real do Teams, com o Mac no mudo ou com fone, e o modelo escolhido acompanhar a fala.

### 2. Núcleo
Portar WAV, divisão em trechos, limpeza, transcrição e revisão.

**Verificar:**
- os mesmos casos de `tests/Transcritor.Testes/Testes.cs`, reescritos em Swift;
- o detector de voz criado 20 vezes sobre o mesmo áudio, com resultado idêntico;
- a mesma gravação dividida em trechos quase iguais aos da versão do Windows.

### 3. Barra de menus
O mesmo menu do Windows, incluindo Pausar, Revisar e a data da versão. O macOS mostra o próprio indicador de gravação; não tentar escondê-lo.

**Verificar:** iniciar, pausar, parar e revisar pela interface; memória devolvida depois de parar.

### 4. Robustez e automação
- Trocar de fone durante a gravação, inclusive Bluetooth.
- Fechar a tampa e voltar.
- Fechar e reabrir o Teams.
- Perguntar no início e no fim da reunião, sem roubar o foco.
- Simular 1 hora de reunião acelerada, como no RECONSTRUIR.md.

### 5. Aplicativo final
Montar o `Transcritor.app` com o motor incluído e assiná-lo sempre com o mesmo certificado. No próprio Mac, isso basta.

Para enviar a outras pessoas, seria preciso o programa pago de desenvolvedores da Apple, com assinatura Developer ID e notarização. Sem isso, o macOS bloqueia a abertura até que o usuário a autorize nos Ajustes.

## Perguntas em aberto

- O tap funciona com o Teams instalado? É a dúvida mais importante: no Windows, a captura equivalente veio muda.
- O turbo acompanha a fala ao vivo num M1?
- Quais processos tocam o som em cada aplicativo?
- O mudo do Teams solta o microfone e confunde a detecção do fim da reunião?

## Fontes

- Apple: [Capturing system audio with Core Audio taps](https://developer.apple.com/documentation/coreaudio/capturing-system-audio-with-core-audio-taps). Traz um projeto de exemplo.
- [AudioCap](https://github.com/insidegui/AudioCap): exemplo comentado. Usa funções privadas para consultar a permissão, com opção de desligá-las; aqui, não usar.
- [Relato sobre o silêncio sem erro](https://dev.to/nickdelv/2000-buffers-of-nothing-3i8).
- [whisper.cpp](https://github.com/ggml-org/whisper.cpp).

A Apple indica o macOS 14.2 como mínimo para os taps; o AudioCap indica o 14.4. Adotamos o 14.4 por segurança.

Como no Windows, o programa não avisa os participantes de que está gravando. Verifique as regras aplicáveis antes de usar.
