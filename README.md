# Transcritor

Transcreve reuniões do Microsoft Teams em texto, quase ao vivo, **sem enviar áudio nem texto para a internet**. Roda no Windows, na bandeja do sistema, e não exige administrador.

```
[14:32:05] [Eu] Bom dia, podemos começar?
[14:32:09] [Outros] Podemos, só falta uma pessoa.
```

O microfone vira `[Eu]` e o som da reunião vira `[Outros]`. Os demais participantes não são distinguidos entre si.

> **Aviso:** o programa não avisa os participantes de que a reunião está sendo gravada. Antes de usar, verifique as leis e as regras da sua organização sobre gravação, consentimento e guarda de arquivos.

## Recursos

- Funciona com o Teams instalado, no Edge ou no Chrome, e escolhe sozinho o aplicativo que está usando o microfone.
- Pergunta se deve transcrever quando uma reunião começa e se deve parar quando ela termina.
- O texto aparece poucos segundos depois de cada fala.
- Guarda o áudio e permite refazer a transcrição com um modelo mais preciso ("Revisar com mais precisão").
- Acompanha a troca de fone e a suspensão do computador.
- Aceita uma lista de nomes e termos para melhorar o reconhecimento.

Usa o [whisper.cpp](https://github.com/ggml-org/whisper.cpp) (por meio do [Whisper.net](https://github.com/sandrohanea/whisper.net)) para transcrever, o detector de voz Silero e o [NAudio](https://github.com/naudio/NAudio) para capturar o áudio.

## Situação

Projeto pessoal, testado em um único computador: Windows 11, Ryzen 5 2600 e 16 GB de RAM. Nele, gasta cerca de 500 MB de memória durante a gravação.

Ainda **não foram testados** em uso real: troca física de fone, suspensão do computador, reuniões longas (só simuladas), outros computadores e outros aplicativos de reunião.

## Limitações

- Só português.
- Erra nomes próprios e termos estrangeiros com frequência.
- Com o Teams instalado, outros sons do computador também entram na transcrição. Com o Teams no navegador, entra só o som daquele navegador.
- O mudo do Teams não silencia o programa; use "Pausar".
- Sem fone, o microfone capta os outros participantes.
- O áudio ocupa cerca de 230 MB por hora, não é criptografado e não é apagado automaticamente.
- O programa não tem assinatura digital, e o Windows pode exibir um aviso ao abri-lo.

## Como compilar

Requisitos: Windows 10 2004 ou mais novo, de 64 bits, e o [SDK do .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0). O SDK pode ser instalado sem administrador; veja o [RECONSTRUIR.md](RECONSTRUIR.md).

**1. Baixe os modelos** (cerca de 830 MB) para `%LOCALAPPDATA%\Transcritor\models`. No PowerShell:

```powershell
$destino = "$env:LOCALAPPDATA\Transcritor\models"
New-Item -ItemType Directory -Force $destino | Out-Null
$modelos = [ordered]@{
  'ggml-small-q8_0.bin'          = 'ggerganov/whisper.cpp', '49c8fb02b65e6049d5fa6c04f81f53b867b5ec9540406812c643f177317f779f'
  'ggml-large-v3-turbo-q5_0.bin' = 'ggerganov/whisper.cpp', '394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2'
  'ggml-silero-v6.2.0.bin'       = 'ggml-org/whisper-vad', '2aa269b785eeb53a82983a20501ddf7c1d9c48e33ab63a41391ac6c9f7fb6987'
}
foreach ($nome in $modelos.Keys) {
  $repositorio, $hash = $modelos[$nome]
  $arquivo = "$destino\$nome"
  curl.exe -L --fail -o $arquivo "https://huggingface.co/$repositorio/resolve/main/$nome"
  if ($LASTEXITCODE) { throw "Falha ao baixar $nome" }
  if ((Get-FileHash $arquivo).Hash -ne $hash) { Remove-Item $arquivo; throw "Hash diferente: $nome" }
}
```

**2. Rode os testes e gere o programa:**

```powershell
dotnet test tests\Transcritor.Testes
.\empacotar.ps1          # gera a pasta app\
.\empacotar.ps1 -Zip     # gera também dist\Transcritor.zip, portátil e com os modelos
```

Se o PowerShell bloquear o script, use `powershell -ExecutionPolicy Bypass -File .\empacotar.ps1`.

**3.** Abra `app\Transcritor.exe`. O ícone aparece na bandeja, perto do relógio.

## Como usar

Com o botão direito no ícone: Iniciar, Pausar, Parar, Abrir transcrição, Revisar com mais precisão, Configurações e Iniciar com o Windows. O ícone fica cinza quando parado, vermelho gravando, amarelo em pausa e azul processando.

Cada reunião vira uma pasta em `%USERPROFILE%\Transcricoes`, com `transcricao.txt`, `eu.wav` e `outros.wav`. A revisão cria `transcricao-revisada.txt`, sem alterar o original.

As configurações ficam em `%LOCALAPPDATA%\Transcritor\config.json`:

| Campo | Para que serve |
|---|---|
| `Aplicativos` | Processos a capturar, como `ms-teams`, `msedge` e `chrome`. `*` grava todo o som do computador. |
| `AplicativosPelaSaidaDeSom` | Aplicativos gravados pela saída de som, e não pelo processo (padrão: `ms-teams`). |
| `Termos` | Nomes e termos que o modelo costuma errar. |
| `PerguntarAoDetectarReuniao` | Liga ou desliga as perguntas automáticas. |
| `PastaTranscricoes`, `Threads`, `ModeloAoVivo`, `ModeloRevisao` | Pasta de saída, núcleos usados e modelos. |

## Estrutura

| Pasta | Conteúdo |
|---|---|
| `src/Transcritor.Core` | Captura, divisão das falas, transcrição e revisão |
| `src/Transcritor` | Ícone na bandeja e avisos |
| `tests/Transcritor.Testes` | Testes automáticos |
| `tools/Prova` | Testes de ponta a ponta e diagnóstico de áudio |
| `spike/Viabilidade` | Medições iniciais de velocidade e precisão |

## Documentação

- [RECONSTRUIR.md](RECONSTRUIR.md): decisões, medições, problemas encontrados e como construir do zero, com ou sem um assistente de programação.
- [RECONSTRUIR-MAC.md](RECONSTRUIR-MAC.md): plano para uma versão de macOS, ainda não testado.

## Licença

[MIT](LICENSE). Os componentes de terceiros têm licenças próprias: whisper.cpp, Whisper.net e NAudio também usam a MIT. Consulte os termos de cada modelo de voz antes de redistribuí-los.
