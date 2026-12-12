# Publica o Xerife PenVirtual no GitHub: código + README e, na Release, o exe com NOME FIXO (Xerife-PenVirtual.exe).
# Link que sempre aponta para a versão mais nova (usado nos botões do site):
#   https://github.com/<conta>/xerife-penvirtual/releases/latest/download/Xerife-PenVirtual.exe
param([string]$Repo = "xerife-penvirtual")
$ErrorActionPreference = "Continue"
Set-Location $PSScriptRoot

$Versao = ([xml](Get-Content src\XerifePenVirtual.csproj -Raw -Encoding UTF8)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$exe = "dist\XerifePenVirtual-$Versao-portatil.exe"
if (-not (Test-Path $exe)) { "Falta $exe"; exit 1 }

$login = gh api user --jq .login
$id = gh api user --jq .id
"Conta: $login  |  versão $Versao"

if (-not (Test-Path ".git")) { git init -b main | Out-Null }
git config user.name "Xerife Tech"
git config user.email "$id+$login@users.noreply.github.com"
git add -A
git diff --cached --quiet
if ($LASTEXITCODE -ne 0) { git commit -q -m "Xerife PenVirtual $Versao" -m "Instale o Windows 10 ou 11 sem pendrive: pendrive de instalação virtual dentro do próprio disco, com instalação personalizada." }

$existe = gh repo view "$login/$Repo" --json name 2>$null
if (-not $existe) {
    gh repo create "$login/$Repo" --public --source . --remote origin --description "Instale o Windows 10 ou 11 sem pendrive: cria um pendrive de instalação virtual dentro do seu disco, com conta local, sem TPM, otimizações e programas pelo winget. Grátis e em português. Criado por Xerife Tech." --homepage "https://xerifetech.com"
} elseif (-not (git remote 2>$null | Select-String origin)) {
    git remote add origin "https://github.com/$login/$Repo.git"
}
git push -u origin main
gh repo edit "$login/$Repo" --add-topic windows --add-topic windows-11 --add-topic windows-10 --add-topic bootable --add-topic usb --add-topic autounattend --add-topic winget --add-topic pt-br

$tmp = Join-Path $env:TEMP "penvirtual-release"
New-Item -ItemType Directory -Force $tmp | Out-Null
$a = Join-Path $tmp "Xerife-PenVirtual.exe"
Copy-Item $exe $a -Force
$s = "$a.sha256"
[IO.File]::WriteAllText($s, ((Get-FileHash $a -Algorithm SHA256).Hash + "  Xerife-PenVirtual.exe`n"))

$notas = @"
## Xerife PenVirtual $Versao

Instale o Windows 10 ou 11 **sem pendrive**: o programa cria um pendrive de instalação virtual dentro do seu próprio disco e coloca **"Instalação do Windows"** no menu de boot.

**Novidades da 1.0.3**
- Boot no mesmo estilo do pendrive de verdade: ao reiniciar, escolha **"Instalação do Windows"** no menu azul (fica 30 segundos na tela).
- O arquivo de resposta (autounattend.xml) fica só na raiz do pendrive virtual, ao lado do setup. O instalador do Windows fica do jeito original da ISO.
- **Corrigido:** em alguns PCs, no reinício do meio da instalação, aparecia a mensagem "Parece que você iniciou uma atualização e inicializou da mídia de instalação" e a instalação não continuava. Agora o PC segue sozinho para o Windows novo até o fim. Se você usa uma versão anterior, baixe esta.

**Presets prontos**
Na tela Personalizar, um clique marca tudo de uma vez (depois você ainda pode mudar o que quiser):
- **Básico**: 6 ajustes essenciais e 5 programas.
- **Gamer**: 13 ajustes de desempenho e 9 programas (Steam, Epic, Discord e mais).
- **Extremo**: as 17 otimizações e 10 programas.
- **Não sei configurar**: o recomendado já marcado, e os programas se instalam sozinhos no primeiro login.

**Download:** **Xerife-PenVirtual.exe** (portátil, não precisa instalar; pede permissão de administrador).

**O que tem:**
- Diminui 10 GB do C: (ou de outra unidade) sem apagar arquivos e copia a ISO para a partição PENVIRTUAL-NAO-APAGAR.
- Funciona em UEFI e BIOS antiga, GPT e MBR. Desfaz tudo sozinho se der erro.
- Instalação personalizada: conta local, pular TPM/Secure Boot, sem exigir internet, 17 otimizações opcionais e 24 programas pelo winget com atalho de um clique.
- Remove o pendrive virtual depois e devolve o espaço ao C:.
- Modo simulação para testar sem mexer no disco.

Se o Windows mostrar "O Windows protegeu o computador", clique em **Mais informações › Executar assim mesmo** (o programa não tem assinatura digital paga).

Totalmente gratuito. Os anúncios são de patrocinadores; quem quiser tirá-los pode apoiar com a chave de apoio opcional.

Criado por **Xerife Tech** · https://www.youtube.com/@xerifetech
"@
$tag = "v$Versao"
gh release view $tag --repo "$login/$Repo" 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) { gh release upload $tag $a $s --repo "$login/$Repo" --clobber }
else { $nf = Join-Path $tmp "notas.md"; [IO.File]::WriteAllText($nf, $notas, (New-Object Text.UTF8Encoding $false)); gh release create $tag $a $s --repo "$login/$Repo" --title "Xerife PenVirtual $Versao" --notes-file $nf --latest }
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue

"PRONTO: https://github.com/$login/$Repo"
"RELEASE: https://github.com/$login/$Repo/releases/tag/$tag"
"LINK: https://github.com/$login/$Repo/releases/latest/download/Xerife-PenVirtual.exe"
