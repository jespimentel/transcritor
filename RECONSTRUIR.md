# Transcritor: como reconstruir do zero

Programa para Windows que transcreve reuniões do Teams em texto, quase ao vivo, sem enviar áudio para a internet e sem exigir administrador. Este documento reúne a especificação, as decisões e os problemas que encontramos.

Para Mac, veja também o [RECONSTRUIR-MAC.md](RECONSTRUIR-MAC.md).

## Como usar este documento

**Com um assistente de programação (Claude Code ou semelhante):** crie uma pasta vazia, coloque este arquivo nela, abra o assistente ali e envie:

> Leia o RECONSTRUIR.md inteiro e construa o programa descrito nele, seguindo a ordem da seção "Etapas". Antes de começar, verifique o processador, a memória, a versão do Windows e as ferramentas instaladas, e me avise se algo mudar as decisões do documento. Ao fim de cada etapa, rode as verificações indicadas e mostre os resultados. Não declare uma etapa pronta sem testá-la. Avise antes de tocar som ou gravar o microfone, e apague as gravações de teste. Pare quando precisar que eu faça uma chamada real no Teams.

**Sem assistente:** leia primeiro "Armadilhas". São os pontos que custam mais tempo.

**Antes de usar em reuniões:** o programa não avisa os participantes de que está gravando. Verifique as regras da sua organização sobre gravação, aviso e guarda dos arquivos. Em computador da empresa, peça autorização à TI.

## O que o programa faz

- Fica na bandeja do sistema e pergunta se deve transcrever quando uma reunião começa.
- Grava duas trilhas separadas: o microfone (`[Eu]`) e o som da reunião (`[Outros]`). Não distingue os outros participantes entre si.
- Grava cada fala em um `.txt` poucos segundos depois de ela terminar.
- Guarda o áudio e permite refazer a transcrição depois, com um modelo mais preciso.

Exemplo de saída:

```
[14:32:05] [Eu] Bom dia, podemos começar?
[14:32:09] [Outros] Podemos, só falta uma pessoa.
```

## Decisões e motivos

| Decisão | Motivo |
|---|---|
| C# com .NET 10 | Usa pouca memória e o SDK pode ser instalado na pasta do usuário. O trabalho pesado roda em código nativo; Rust traria pouco ganho e exigiria um compilador C++. |
| Whisper.net 1.9.6 (whisper.cpp) | Traz as bibliotecas nativas prontas e já inclui o detector de voz Silero. |
| NAudio.Wasapi 3.4.0 | Já oferece captura do som de um processo específico. |
| Só CPU | A placa de vídeo de teste tinha 2 GB, quase metade em uso. Com uma placa melhor, vale reavaliar. |
| Modelo `small-q8_0` ao vivo | Melhor equilíbrio entre velocidade e precisão no processador de teste. |
| Modelo `large-v3-turbo-q5_0` na revisão | Mais preciso, mas mais lento que o tempo real nesse processador. |
| WAV como fila em disco | Se o processador atrasar, o áudio se acumula no disco, não na memória. |

### Medições

Processador Ryzen 5 2600 (6 núcleos), 16 GB de RAM, 6 threads. Foram 8 frases lidas em português (106 s) do conjunto público FLEURS. A amostra é pequena: use os números para comparar, não como garantia.

| Modelo | Margem de contexto | Tempo por 1 s de áudio | Palavras erradas |
|---|---|---|---|
| small-q5_1 | 100 | 0,34 s | 10,1% |
| small-q8_0 | 100 | 0,28 s | 9,1% |
| **small-q8_0** | **300** | **0,31 s** | **7,7%** |
| small-q8_0 | completo (30 s) | 0,52 s | 6,7% |
| large-v3-turbo-q5_0 | 100 | cerca de 1,36 s | cerca de 6% (só 5 das 8 frases) |

A "margem de contexto" está explicada na armadilha 3. Com 4 threads em vez de 6, o `small-q8_0` com margem 100 passou de 0,28 para 0,33 s.

## Armadilhas

### 1. O Teams instalado devolve silêncio na captura por processo
Capturar só o som do `ms-teams.exe` (process loopback) não dá erro, mas a trilha vem muda. Há um relato igual em <https://github.com/microsoft/Windows-classic-samples/issues/414>. Com o Edge a captura por processo funcionou, inclusive com o Teams no navegador.

**Solução:** para o Teams instalado, gravar a saída de som (device loopback) que ele está usando, achada pelas sessões de áudio ativas do processo. O custo é que outros sons na mesma saída também entram.

**Lição:** um programa qualquer tocando som não substitui o teste com o Teams real.

### 2. O detector de voz falha de vez em quando se não for zerado
Usado em fluxo (`DetectSpeechNoReset`), o detector Silero do Whisper.net começa com lixo de memória. Às vezes não detecta fala nenhuma e nada é transcrito, sem erro algum; às vezes detecta fala demais.

**Solução:** chamar `ResetState()` logo depois de criar o detector. Sem isso, o mesmo áudio dava de 0 a 35 s de fala; com isso, deu sempre 27,2 s.

**Sintoma para reconhecer:** o áudio está bom, o `.txt` fica vazio e o programa quase não usa o processador.

### 3. O Whisper processa sempre 30 segundos
Mesmo para uma fala de 3 s. **Solução:** limitar o contexto com `WithAudioContextSize(segundos * 50 + margem)`, até 1500. Margem pequena demais piora o texto; usamos 300 ao vivo e 100 na revisão.

### 4. Bibliotecas do Visual C++
O whisper.cpp depende de `msvcp140`, `vcruntime140`, `vcruntime140_1` e `vcomp140`. Num PC sem elas, o programa pode não funcionar, e instalá-las normalmente exige administrador.

**Solução:** copiar as quatro DLLs para `runtimes\win-x64`, **ao lado de `whisper.dll`**. Na pasta do executável não basta: o Windows continuou usando as do sistema. Confira pela lista de módulos carregados do processo.

### 5. A saída de som não envia nada quando está ociosa
Sem dados novos, a última fala fica presa até o próximo som. **Solução:** completar a trilha com silêncio quando ela se atrasar em relação ao relógio (usamos 1,5 s de tolerância).

### 6. Detectar o fim da reunião
Uma aba qualquer do navegador pode manter o som ativo e fazer a reunião parecer eterna. **Solução:** observar só o aplicativo em que a reunião foi vista. O uso do microfone indica o começo; a ausência de microfone e de som nesse aplicativo indica o fim.

### 7. O Whisper inventa texto
Em ruído ou silêncio surgem coisas como "[Som de futebol]" ou créditos de legenda. **Solução:** só transcrever onde há voz, remover marcações entre colchetes e frases inventadas conhecidas, e reduzir repetições em laço (6 vezes ou mais).

### 8. Outras
- No NuGet, `NAudio.Wasapi` tem uma versão 22.0.0 publicada por engano em 2022 e já retirada da listagem. Use a 3.4.0.
- O mudo do Teams não impede o programa de ouvir o microfone; por isso existe o botão Pausar.
- Sem fone, o microfone capta os outros participantes, e a fala pode aparecer duas vezes.
- Não deixe duas versões do programa em pastas diferentes: testamos a antiga achando que era a nova. Mostre a data da versão no menu.

## Arquitetura

```
Microfone ───────→ eu.wav ─────┐
                               ├→ detector de voz → fila de trechos → Whisper → transcricao.txt
Som da reunião ──→ outros.wav ─┘
```

Projetos: `src/Transcritor.Core` (núcleo), `src/Transcritor` (bandeja, WinForms), `tests` (xUnit) e `tools/Prova` (testes de ponta a ponta, sem interface). Alvo `net10.0-windows10.0.19041.0`, `win-x64`.

**Arquivo WAV:** 16 kHz, 16 bits, mono. Leitura e escrita simultâneas no mesmo arquivo. Atualizar o cabeçalho a cada 5 s e, ao abrir, confiar no tamanho real do arquivo, para recuperar gravações interrompidas.

**Captura:**
- Pedir ao Windows o formato de 16 kHz mono, com buffer de 500 ms.
- Usar o horário de cada pacote (QPC) para preencher lacunas com silêncio e manter as trilhas no mesmo relógio.
- A cada segundo, conferir se o aplicativo ou o dispositivo mudou e, se mudou, reabrir. Usar o microfone e a saída que a reunião estiver usando; sem reunião, o padrão do Windows.
- Entre os aplicativos configurados (`ms-teams`, `msedge`, `chrome`), preferir o que está com o microfone aberto. Na captura por processo, escolher o processo mais antigo com aquele nome e incluir os filhos.
- Reabrir o microfone se ele passar 5 s sem enviar dados. Avisar se uma trilha ficar 1 minuto sem som.

**Divisão em trechos:** blocos de 4096 amostras (256 ms), com um detector por trilha.
- Um bloco tem voz a partir de 0,06 s de fala. Blocos de silêncio digital nem chegam ao detector.
- O trecho começa um bloco antes da voz e termina após 3 blocos sem voz.
- Depois de 12 s, cortar no primeiro bloco sem voz. Aos 20 s, cortar no ponto mais silencioso dos últimos 3 s.
- Descartar trechos com menos de 0,2 s de voz.

**Transcrição:** um só modelo na memória, carregado ao iniciar e liberado ao parar. Idioma fixo em português, sem contexto entre trechos. Completar com silêncio trechos menores que 1,25 s. Uma falha num trecho não pode derrubar os demais. Aceitar uma lista de nomes e termos como dica (`WithPrompt`).

**Revisão:** refazer a divisão a partir dos WAV, ordenar os trechos das duas trilhas por horário, transcrever com o modelo maior e gravar em outro arquivo, sem alterar o original. Permitir cancelar.

**Bandeja:** instância única; prioridade de processo abaixo do normal, para não atrapalhar a reunião. Menu: Iniciar, Pausar, Parar, Abrir transcrição, Abrir pasta, Revisar (últimas 10 gravações), Cancelar revisão, Configurações, Iniciar com o Windows (chave `Run` do usuário, desligado por padrão), Sair e a data da versão.

**Automação:** a cada 5 s, verificar se há reunião. Perguntar uma vez por reunião, em uma janela que não rouba o foco. Um minuto após o fim, perguntar se deve parar; sem resposta em 2 minutos, parar.

**Energia:** impedir a suspensão por inatividade durante a gravação. Se o PC for suspenso, retomar na volta; após 10 minutos, encerrar.

**Arquivos:** `%USERPROFILE%\Transcricoes\<data e hora>\` para as reuniões e `%LOCALAPPDATA%\Transcritor` para configurações e modelos. Procurar os modelos primeiro na pasta `models` ao lado do programa.

## Etapas

### 1. Ambiente e viabilidade
1. Instalar o SDK do .NET 10 sem administrador, com o script oficial: baixar <https://dot.net/v1/dotnet-install.ps1>, conferir a assinatura da Microsoft e executar com `-Channel 10.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet" -NoPath`.
2. Baixar os modelos para `%LOCALAPPDATA%\Transcritor\models` e conferir o SHA-256:

| Arquivo | Repositório no Hugging Face | SHA-256 |
|---|---|---|
| `ggml-small-q8_0.bin` | `ggerganov/whisper.cpp` | `49c8fb02b65e6049d5fa6c04f81f53b867b5ec9540406812c643f177317f779f` |
| `ggml-large-v3-turbo-q5_0.bin` | `ggerganov/whisper.cpp` | `394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2` |
| `ggml-silero-v6.2.0.bin` | `ggml-org/whisper-vad` | `2aa269b785eeb53a82983a20501ddf7c1d9c48e33ab63a41391ac6c9f7fb6987` |

3. Medir velocidade, memória e erros no seu PC, com áudio real. As frases do FLEURS estão em `google/fleurs`, pasta `data/pt_br`; basta baixar o começo de `audio/test.tar.gz`. Medir um modelo por vez.

**Verificar:** o modelo ao vivo precisa ficar bem abaixo de 1 s por segundo de áudio. O nosso ficou em 0,31 s.

### 2. Núcleo
Construir WAV, captura, divisão em trechos, transcrição e revisão.

**Verificar:**
- Testes automáticos da divisão em trechos, da limpeza de texto e da leitura de WAV não fechado.
- Criar o detector de voz pelo menos 20 vezes sobre o mesmo áudio: o resultado tem de ser idêntico.
- **Chamada real no Teams instalado e no navegador**, com as duas trilhas preenchidas. Não avance sem isso.

### 3. Bandeja
**Verificar:** iniciar, pausar, parar e revisar pela interface; memória devolvida depois de parar.

### 4. Robustez
**Verificar:** simular 1 hora de reunião, injetando áudio direto nas trilhas, em velocidade acelerada e sem som nem microfone. A memória não pode crescer continuamente e a fila precisa se recuperar. A nossa ficou entre 326 e 503 MB, com até 1,2 GB reservados.

### 5. Automação e pacote
Publicar com o .NET incluído (`SelfContained=true`), manter só `runtimes\win-x64`, copiar as DLLs do Visual C++ (armadilha 4) e gerar um zip com os modelos. O nosso tem 900 MB.

**Verificar:** extrair o zip em uma pasta com espaço e acento no nome, esconder os modelos locais, transcrever uma fala e confirmar que o .NET, o Whisper e as DLLs vieram do pacote.

## O que ainda não foi testado

- Troca física de fone durante a gravação.
- Suspensão real do computador (só simulada).
- A opção "Iniciar com o Windows".
- O pacote em outro computador.
- Reunião real de longa duração (só simulada).
- Zoom, Meet e WhatsApp.

## Limitações conhecidas

- Nomes próprios e termos estrangeiros saem errados com frequência, mesmo na revisão.
- O áudio ocupa cerca de 230 MB por hora, não é criptografado e não é apagado automaticamente.
- O programa não tem assinatura digital; o Windows ou a TI podem bloqueá-lo.
