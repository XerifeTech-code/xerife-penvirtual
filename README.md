<p align="center">
  <img src="docs/logo.png" width="128" alt="Logo do Xerife PenVirtual">
</p>

<h1 align="center">Xerife PenVirtual</h1>

<p align="center">
  <b>Instale o Windows 10 ou 11 sem pendrive.</b><br>
  Escolha a ISO e ele cria um "pendrive de instalação virtual" dentro do seu próprio disco, com a entrada
  <b>Instalação do Windows</b> no menu de boot. Reiniciou, escolheu, instalou.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/vers%C3%A3o-1.0.3-22E1FF?style=for-the-badge" alt="Versão 1.0.3">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-2B2B2B?style=for-the-badge&logo=windows" alt="Windows 10 e 11">
  <img src="https://img.shields.io/badge/idioma-pt--BR-3DFF9A?style=for-the-badge" alt="Português do Brasil">
  <img src="https://img.shields.io/badge/pre%C3%A7o-gr%C3%A1tis-FFD34D?style=for-the-badge" alt="Grátis">
</p>

<p align="center">
  <a href="../../releases/latest/download/Xerife-PenVirtual.exe"><b>⬇ Baixar o Xerife PenVirtual</b></a> &nbsp;·&nbsp;
  <a href="../../releases/latest">📋 Novidades da versão</a> &nbsp;·&nbsp;
  <a href="https://www.youtube.com/@xerifetech">▶ Canal Xerife Tech</a>
</p>

![Tela principal do Xerife PenVirtual com uma ISO do Windows 11 carregada](docs/01-criar.png)

---

## Sumário
- [O que é](#o-que-é)
- [Download](#download)
- [Passo a passo](#passo-a-passo)
- [Personalizar a instalação](#personalizar-a-instalação)
- [Remover o pendrive virtual depois](#remover-o-pendrive-virtual-depois)
- [Segurança: o que ele faz e o que ele não faz](#segurança-o-que-ele-faz-e-o-que-ele-não-faz)
- [Perguntas frequentes](#perguntas-frequentes)
- [Como funciona por dentro](#como-funciona-por-dentro)
- [Compilar a partir do código](#compilar-a-partir-do-código)
- [Licença](#licença)

---

## O que é

Para formatar um PC normalmente você precisa de um pendrive de 8 GB, de um programa para gravar a ISO e de mexer na BIOS para dar boot por ele. O **Xerife PenVirtual** pula tudo isso:

1. **Diminui 10 GB** da unidade C: (ou de outra unidade que você escolher), **sem apagar nenhum arquivo**.
2. Cria nesse espaço a partição **PENVIRTUAL-NAO-APAGAR** e **copia os arquivos da ISO** para ela, como se fosse um pendrive.
3. Coloca a opção **"Instalação do Windows"** no menu de inicialização do próprio Windows.
4. Guarda **uma cópia da ferramenta** lá dentro, para você remover tudo depois e devolver o espaço ao C:.

Funciona em PCs com **UEFI ou BIOS antiga (Legacy)**, discos **GPT ou MBR**, SSD, NVMe ou HD.

## Download

| Arquivo | O que é |
|---|---|
| [**Xerife-PenVirtual.exe**](../../releases/latest/download/Xerife-PenVirtual.exe) | Programa portátil: não precisa instalar. Pede permissão de administrador ao abrir. |

Requisitos: Windows 10 ou 11 de 64 bits, 10 GB livres no disco e a **ISO oficial** do Windows 10 ou 11 (baixe no site da Microsoft).

Se o Windows mostrar "O Windows protegeu o computador", clique em **Mais informações › Executar assim mesmo** (o programa não tem assinatura digital paga).

## Passo a passo

| | |
|---|---|
| **1. Escolha a ISO** | Arraste a ISO para a janela ou clique para procurar. O programa confere se ela é válida, a versão, a arquitetura (x64) e o idioma. |
| **2. Escolha de onde tirar o espaço** | Por padrão, 10 GB do C:. A barra mostra como o disco vai ficar. |
| **3. Personalize (opcional)** | Conta local, pular requisitos, otimizações e programas. Veja abaixo. |
| **4. Criar pendrive virtual** | Leva poucos minutos. Se algo falhar no meio, **ele desfaz tudo sozinho**. |
| **5. Reiniciar e instalar** | O botão reinicia o PC; no menu azul, escolha "Instalação do Windows". |

![Criação do pendrive virtual em andamento](docs/06-progresso.png)

> **Muito importante na hora de instalar:** na tela "Onde deseja instalar o Windows?", **não apague a partição PENVIRTUAL-NAO-APAGAR**. Ela é o pendrive virtual; se for apagada, a instalação para no meio. As outras (a do Windows antigo) você pode excluir ou formatar à vontade.

## Personalizar a instalação

Na aba **Personalizar**, o programa grava um arquivo de resposta (`autounattend.xml`) dentro do pendrive virtual. O Windows novo já se instala do seu jeito:

**Presets prontos (um clique marca tudo; depois você ainda pode mudar)**
- **Básico**: 6 ajustes essenciais e 5 programas.
- **Gamer**: 13 ajustes de desempenho e 9 programas (Steam, Epic Games, Discord e mais).
- **Extremo**: as 17 otimizações e 10 programas.
- **Não sei configurar**: o recomendado já marcado, e os programas se instalam sozinhos no primeiro login.

**Conta e instalação**
- Conta **local** de administrador (sem conta Microsoft, sem e-mail), com ou sem senha.
- **Pular os requisitos do Windows 11** (TPM 2.0, Secure Boot, 4 GB de RAM, processador).
- **Não exigir internet** na instalação.
- Pular as telas de privacidade e licença; entrar sozinho no primeiro login.
- Nome do PC e edição (Home/Pro) opcionais.

![Aba Conta e instalação](docs/02-conta.png)

**17 otimizações opcionais** (aplicadas só no Windows novo): remover apps inúteis, desativar telemetria, sem anúncios e sugestões, tirar o Bing do Iniciar, desativar Widgets, Copilot e Recall, não criptografar o disco sozinho (BitLocker automático), desligar Game DVR, programas sem atraso na inicialização, não reiniciar sozinho por atualização, mostrar extensões dos arquivos, Explorador em "Este Computador", menu clássico do botão direito, Iniciar à esquerda, tema escuro, plano de energia Desempenho máximo e desativar hibernação.

![Aba Otimizações](docs/03-otimizacoes.png)

**24 programas pelo winget**: Chrome, Firefox, Brave, 7-Zip, WinRAR, Notepad++, PowerToys, AnyDesk, qBittorrent, VLC, K-Lite, OBS Studio, Discord, Telegram, WhatsApp, Zoom, Adobe Reader, LibreOffice, Steam, Epic Games, DirectX, Visual C++, .NET 8 e VS Code. No Windows novo aparece o atalho **"Instalar Programas (Xerife)"** na área de trabalho: um clique e instala todos. Se preferir, marque "Instalar sozinho no primeiro login".

![Aba Programas](docs/04-programas.png)

## Remover o pendrive virtual depois

Com o Windows novo instalado, abra `XerifePenVirtual\XerifePenVirtual.exe` dentro do pendrive virtual (ou baixe o programa de novo) e vá em **Remover pendrive**. Ele apaga a partição, devolve os 10 GB ao C: e tira a entrada do menu de boot.

![Tela Remover pendrive](docs/08-remover.png)

## Segurança: o que ele faz e o que ele não faz

- **Não apaga seus arquivos.** Ele só diminui a unidade usando o espaço livre (o mesmo que o Gerenciamento de Disco do Windows faz).
- **Faz backup do boot** (`bcdedit /export`) antes de qualquer mudança, em `C:\ProgramData\XerifePenVirtual`.
- **Desfaz tudo** se der erro ou se você cancelar no meio.
- Com **BitLocker** ligado, ele avisa e suspende a proteção só pelos próximos reinícios.
- **Modo simulação** (botão na barra lateral): faz o processo inteiro num disco de mentira, sem tocar no seu PC. Ótimo para ver como funciona antes.

## Perguntas frequentes

**Funciona em notebook?** Sim, UEFI ou Legacy, qualquer marca.

**Posso usar uma ISO modificada?** Pode, desde que tenha `sources\boot.wim` e `sources\install.wim` ou `install.esd`. ISO de ARM64 não roda em PC x64 e o programa avisa.

**E se o PC não mostrar o menu de boot?** O programa deixa o menu na tela por 30 segundos. Quando a própria instalação reiniciar o PC, não escolha nada: ele segue sozinho para o Windows novo.

**É pago?** Não. O Xerife PenVirtual é **totalmente gratuito**. Ele mostra anúncios discretos de patrocinadores; quem quiser tirá-los pode apoiar com um Pix de R$ 10 e recebe uma **chave de apoio** que vale em qualquer computador. É só apoio: o programa é completo para todos.

## Como funciona por dentro

- **C# / WPF (.NET Framework 4.8)**, um único `.exe` portátil.
- Partições pelos cmdlets de armazenamento do Windows (`Resize-Partition`, `New-Partition`, `Format-Volume`).
- Boot por **ramdisk**: a entrada "Instalação do Windows" carrega o `sources\boot.wim` direto da partição (`bcdedit`, com `winload.efi` ou `winload.exe`).
- O `autounattend.xml` fica só na raiz do pendrive virtual, ao lado do `setup.exe`; os scripts de pós-instalação vão embutidos nele.
- Testes: `testes\Testes.exe --sim` (98 verificações num disco simulado) e `--vhd` (40 verificações num disco virtual VHDX de verdade, conferindo que o boot do PC fica igual).

## Compilar a partir do código

Precisa do .NET SDK 8 (compila para .NET Framework 4.8):

```powershell
cd src
dotnet build -c Release
# o exe fica em src\bin\Release\net48\XerifePenVirtual.exe
```

## Licença

Gratuito para uso pessoal e profissional. Veja [LICENCA.txt](LICENCA.txt).
Criado por **Xerife Tech** · [youtube.com/@xerifetech](https://www.youtube.com/@xerifetech) · [xerifetech.com](https://xerifetech.com)

"Windows" é marca registrada da Microsoft. Este projeto não é afiliado à Microsoft.
