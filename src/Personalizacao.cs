using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;

namespace PenVirtual
{
    public class Item
    {
        public string Id, Nome, Descricao, Grupo;
        public bool Padrao;
        public string Fonte = "winget";   // programas
        public string Maquina = "";       // otimizações: PowerShell rodando como SYSTEM (specialize)
        public string Usuario = "";       // otimizações: PowerShell com $H = raiz do registro do usuário
        public string PrimeiroLogon = ""; // otimizações: PowerShell no primeiro login (admin)
        public Item(string id, string nome, string desc, bool padrao, string grupo = "")
        { Id = id; Nome = nome; Descricao = desc; Padrao = padrao; Grupo = grupo; }
    }

    /// <summary>Escolhas da aba "Personalizar": viram o autounattend.xml + scripts de pós-instalação.</summary>
    public class Personalizacao
    {
        public bool Ativa = true;
        public string Usuario = "Usuario";
        public string Senha = "";
        public string NomePc = "";
        public string Edicao = "";          // "", "Home", "Pro"
        public bool PularRequisitos = true;
        public bool SemInternet = true;
        public bool PularPrivacidade = true;
        public bool LoginAutomatico = true;
        public bool InstalarProgramasSozinho = false;
        public HashSet<string> Otimizacoes = new HashSet<string>(Catalogo.Otimizacoes.Where(o => o.Padrao).Select(o => o.Id));
        public HashSet<string> Programas = new HashSet<string>(Catalogo.Programas.Where(o => o.Padrao).Select(o => o.Id));

        public static readonly Dictionary<string, string> ChavesGenericas = new Dictionary<string, string>
        {
            // chaves genéricas públicas da Microsoft: só escolhem a edição, não ativam
            { "Home", "YTMG3-N6DKC-DKB77-7M9GH-8HVX7" },
            { "Pro",  "VK7JG-NPHTM-C97JM-9MPGT-3V66T" },
        };

        public string Validar()
        {
            if (!Ativa) return null;
            var u = (Usuario ?? "").Trim();
            if (u.Length == 0) return "Digite um nome para a conta local.";
            if (u.Length > 20) return "O nome da conta pode ter no máximo 20 letras.";
            if (u.IndexOfAny("\"/\\[]:;|=,+*?<>@%'`$".ToCharArray()) >= 0) return "O nome da conta não pode ter símbolos como \" / \\ [ ] : ; | = , + * ? < > @ % ' $";
            var proibidos = new[] { "administrator", "administrador", "guest", "convidado", "defaultaccount", "system", "user", "users", "admin" };
            if (proibidos.Contains(u.ToLowerInvariant())) return "Esse nome é reservado pelo Windows. Escolha outro (ex.: seu nome).";
            var pc = (NomePc ?? "").Trim();
            if (pc.Length > 15) return "O nome do PC pode ter no máximo 15 letras.";
            if (pc.Length > 0 && (pc.Any(c => !(char.IsLetterOrDigit(c) && c < 128) && c != '-') || pc.All(char.IsDigit)))
                return "O nome do PC só pode ter letras sem acento, números e hífen.";
            return null;
        }

        public void Salvar(string caminho)
        {
            var d = new Dictionary<string, string>
            {
                { "ativa", Ativa ? "1" : "0" }, { "usuario", Usuario }, { "nomePc", NomePc }, { "edicao", Edicao },
                { "pularRequisitos", PularRequisitos ? "1" : "0" }, { "semInternet", SemInternet ? "1" : "0" },
                { "pularPrivacidade", PularPrivacidade ? "1" : "0" }, { "loginAutomatico", LoginAutomatico ? "1" : "0" },
                { "instalarSozinho", InstalarProgramasSozinho ? "1" : "0" },
                { "otimizacoes", string.Join(",", Otimizacoes) }, { "programas", string.Join(",", Programas) },
            };
            Util.GravarIni(caminho, d);   // a senha nunca é salva
        }

        public static Personalizacao Carregar(string caminho)
        {
            var p = new Personalizacao();
            var d = Util.LerIni(caminho);
            if (d.Count == 0) return p;
            string v;
            Func<string, bool, bool> b = (k, pad) => d.TryGetValue(k, out v) ? v == "1" : pad;
            p.Ativa = b("ativa", true);
            if (d.TryGetValue("usuario", out v) && v.Length > 0) p.Usuario = v;
            if (d.TryGetValue("nomePc", out v)) p.NomePc = v;
            if (d.TryGetValue("edicao", out v)) p.Edicao = v;
            p.PularRequisitos = b("pularRequisitos", true);
            p.SemInternet = b("semInternet", true);
            p.PularPrivacidade = b("pularPrivacidade", true);
            p.LoginAutomatico = b("loginAutomatico", true);
            p.InstalarProgramasSozinho = b("instalarSozinho", false);
            if (d.TryGetValue("otimizacoes", out v)) p.Otimizacoes = new HashSet<string>(v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Where(x => Catalogo.Otimizacoes.Any(o => o.Id == x)));
            if (d.TryGetValue("programas", out v)) p.Programas = new HashSet<string>(v.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Where(x => Catalogo.Programas.Any(o => o.Id == x)));
            return p;
        }
    }

    public static class Catalogo
    {
        const string CDM = @"$H\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        const string ADV = @"$H\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        public static readonly string[] AppsInuteis =
        {
            "Clipchamp.Clipchamp", "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.BingSearch", "Microsoft.GetHelp",
            "Microsoft.Getstarted", "Microsoft.MicrosoftOfficeHub", "Microsoft.MicrosoftSolitaireCollection", "Microsoft.People",
            "Microsoft.PowerAutomateDesktop", "Microsoft.Todos", "Microsoft.WindowsFeedbackHub", "Microsoft.WindowsMaps",
            "Microsoft.549981C3F5F10", "Microsoft.Windows.DevHome", "MSTeams", "Microsoft.OutlookForWindows",
            "microsoft.windowscommunicationsapps", "MicrosoftCorporationII.MicrosoftFamily", "Microsoft.ZuneVideo",
            "Microsoft.MixedReality.Portal", "Microsoft.SkypeApp", "Microsoft.Wallet", "Microsoft.3DBuilder", "Microsoft.Microsoft3DViewer",
        };

        public static readonly List<Item> Otimizacoes = new List<Item>
        {
            new Item("bloat", "Remover apps inúteis", "Tira Clipchamp, Notícias, Clima, Solitaire, Dicas, Teams pessoal, Outlook novo, Mapas e outros que vêm de fábrica.", true, "Limpeza")
            {
                Maquina = "$lista = @('" + string.Join("','", AppsInuteis) + "')\r\n" +
@"Get-AppxProvisionedPackage -Online | Where-Object { $lista -contains $_.DisplayName } | ForEach-Object { try { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName -ErrorAction Stop | Out-Null; Write-Output ('removido: ' + $_.DisplayName) } catch { Write-Output ('nao removido: ' + $_.DisplayName) } }",
                PrimeiroLogon = "$lista = @('" + string.Join("','", AppsInuteis) + "')\r\n" +
@"Get-AppxPackage | Where-Object { $lista -contains $_.Name } | ForEach-Object { try { Remove-AppxPackage -Package $_.PackageFullName -ErrorAction Stop } catch {} }",
            },
            new Item("telemetria", "Desativar telemetria", "Para o envio de dados de uso para a Microsoft (serviço DiagTrack, ID de anúncios, experiências personalizadas).", true, "Privacidade")
            {
                Maquina =
@"RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection' 'AllowTelemetry' 0
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\DataCollection' 'DoNotShowFeedbackNotifications' 1
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo' 'DisabledByGroupPolicy' 1
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\SQMClient\Windows' 'CEIPEnable' 0
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\AppCompat' 'AITEnable' 0
foreach ($s in 'DiagTrack','dmwappushservice') { try { Set-Service -Name $s -StartupType Disabled -ErrorAction Stop } catch {} }
foreach ($t in '\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser','\Microsoft\Windows\Customer Experience Improvement Program\Consolidator','\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip') { schtasks.exe /Change /TN $t /Disable 2>$null | Out-Null }",
                Usuario =
@"RegX '$H\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo' 'Enabled' 0
RegX '$H\Software\Microsoft\Windows\CurrentVersion\Privacy' 'TailoredExperiencesWithDiagnosticDataEnabled' 0
RegX '$H\Software\Microsoft\Siuf\Rules' 'NumberOfSIUFInPeriod' 0",
            },
            new Item("anuncios", "Sem anúncios e sugestões", "Desliga apps sugeridos no Iniciar, dicas, propagandas na tela de bloqueio e instalação silenciosa de apps.", true, "Privacidade")
            {
                Maquina =
@"RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\CloudContent' 'DisableWindowsConsumerFeatures' 1
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\CloudContent' 'DisableConsumerAccountStateContent' 1
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\CloudContent' 'DisableSoftLanding' 1",
                Usuario =
"foreach ($n in 'ContentDeliveryAllowed','FeatureManagementEnabled','OemPreInstalledAppsEnabled','PreInstalledAppsEnabled','PreInstalledAppsEverEnabled','SilentInstalledAppsEnabled','SoftLandingEnabled','SystemPaneSuggestionsEnabled','RotatingLockScreenOverlayEnabled','SubscribedContentEnabled','SubscribedContent-310093Enabled','SubscribedContent-338387Enabled','SubscribedContent-338388Enabled','SubscribedContent-338389Enabled','SubscribedContent-338393Enabled','SubscribedContent-353694Enabled','SubscribedContent-353696Enabled','SubscribedContent-353698Enabled') { RegX '" + CDM + @"' $n 0 }
RegX '" + ADV + @"' 'ShowSyncProviderNotifications' 0
RegX '" + ADV + @"' 'Start_IrisRecommendations' 0
RegX '$H\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement' 'ScoobeSystemSettingEnabled' 0",
            },
            new Item("bing", "Tirar o Bing do Iniciar", "A pesquisa do Menu Iniciar procura só no PC, sem resultados da web.", true, "Privacidade")
            {
                Maquina = @"RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Explorer' 'DisableSearchBoxSuggestions' 1
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Windows Search' 'DisableWebSearch' 1
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Windows Search' 'ConnectedSearchUseWeb' 0",
                Usuario = @"RegX '$H\Software\Policies\Microsoft\Windows\Explorer' 'DisableSearchBoxSuggestions' 1
RegX '$H\Software\Microsoft\Windows\CurrentVersion\Search' 'BingSearchEnabled' 0",
            },
            new Item("widgets", "Desativar Widgets e Notícias", "Remove o painel de notícias/clima da barra de tarefas.", true, "Desempenho")
            {
                Maquina = @"RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Dsh' 'AllowNewsAndInterests' 0
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Windows Feeds' 'EnableFeeds' 0",
            },
            new Item("copilot", "Desativar Copilot e Recall", "Desliga o Copilot e a captura de tela do Recall (IA do Windows).", true, "Privacidade")
            {
                Maquina = @"RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot' 'TurnOffWindowsCopilot' 1
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsAI' 'DisableAIDataAnalysis' 1
RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsAI' 'AllowRecallEnablement' 0
Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -like '*Copilot*' } | ForEach-Object { try { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName | Out-Null } catch {} }",
                Usuario = @"RegX '$H\Software\Policies\Microsoft\Windows\WindowsCopilot' 'TurnOffWindowsCopilot' 1
RegX '" + ADV + @"' 'ShowCopilotButton' 0",
            },
            new Item("bitlocker", "Não criptografar o disco sozinho", "Impede o Windows 11 de ligar o BitLocker automático (evita perder dados se a chave sumir e deixa o disco mais rápido).", true, "Desempenho")
            {
                Maquina = @"RegX 'HKLM:\SYSTEM\CurrentControlSet\Control\BitLocker' 'PreventDeviceEncryption' 1",
            },
            new Item("gamedvr", "Desligar Game DVR", "Para a gravação de jogos em segundo plano (ganha FPS em jogos).", true, "Desempenho")
            {
                Maquina = @"RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\GameDVR' 'AllowGameDVR' 0",
                Usuario = @"RegX '$H\System\GameConfigStore' 'GameDVR_Enabled' 0
RegX '$H\Software\Microsoft\Windows\CurrentVersion\GameDVR' 'AppCaptureEnabled' 0",
            },
            new Item("semAtraso", "Iniciar programas sem atraso", "Os programas da inicialização abrem logo depois do login, sem a espera de 10 segundos.", true, "Desempenho")
            {
                Usuario = @"RegX '$H\Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize' 'StartupDelayInMSec' 0",
            },
            new Item("semReiniciar", "Não reiniciar sozinho por atualização", "O Windows Update não reinicia o PC enquanto você estiver usando.", true, "Atualizações")
            {
                Maquina = @"RegX 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU' 'NoAutoRebootWithLoggedOnUsers' 1",
            },
            new Item("extensoes", "Mostrar extensões dos arquivos", "Mostra .exe, .pdf, .jpg nos nomes (mais seguro contra vírus disfarçado).", true, "Visual")
            {
                Usuario = "RegX '" + ADV + "' 'HideFileExt' 0",
            },
            new Item("estePc", "Explorador abre em \"Este Computador\"", "Ao abrir o Explorador de Arquivos, mostra as unidades em vez do Início.", false, "Visual")
            {
                Usuario = "RegX '" + ADV + "' 'LaunchTo' 1",
            },
            new Item("menuClassico", "Menu do botão direito clássico", "Volta o menu completo do Windows 10 no botão direito (Windows 11).", false, "Visual")
            {
                Usuario = @"RegX '$H\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32' '(default)' '' 'String'",
            },
            new Item("iniciarEsquerda", "Botão Iniciar à esquerda", "Barra de tarefas alinhada à esquerda, como no Windows 10.", false, "Visual")
            {
                Usuario = "RegX '" + ADV + "' 'TaskbarAl' 0",
            },
            new Item("escuro", "Tema escuro", "Deixa o Windows e os apps no modo escuro.", false, "Visual")
            {
                Usuario = @"RegX '$H\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' 'AppsUseLightTheme' 0
RegX '$H\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' 'SystemUsesLightTheme' 0",
            },
            new Item("energia", "Plano de energia Desempenho máximo", "Liga o plano de energia mais rápido (bom para PC de mesa; em notebook gasta mais bateria).", false, "Desempenho")
            {
                PrimeiroLogon = @"$o = powercfg.exe -duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61 2>$null
$g = [regex]::Match(($o -join ' '), '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}').Value
if ($g) { powercfg.exe -setactive $g } else { powercfg.exe -setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c }",
            },
            new Item("hibernacao", "Desativar hibernação", "Apaga o arquivo hiberfil.sys e libera alguns GB no C: (desliga também a Inicialização Rápida).", false, "Limpeza")
            {
                PrimeiroLogon = "powercfg.exe /hibernate off",
            },
        };

        public static readonly List<Item> Programas = new List<Item>
        {
            new Item("Google.Chrome", "Google Chrome", "Navegador", true, "Navegadores"),
            new Item("Mozilla.Firefox.pt-BR", "Firefox", "Navegador", false, "Navegadores"),
            new Item("Brave.Brave", "Brave", "Navegador com bloqueio de anúncios", false, "Navegadores"),
            new Item("7zip.7zip", "7-Zip", "Abre .zip, .rar, .7z", true, "Utilitários"),
            new Item("RARLab.WinRAR", "WinRAR", "Compactador", false, "Utilitários"),
            new Item("Notepad++.Notepad++", "Notepad++", "Editor de texto", false, "Utilitários"),
            new Item("Microsoft.PowerToys", "PowerToys", "Ferramentas extras da Microsoft", false, "Utilitários"),
            new Item("AnyDesk.AnyDesk", "AnyDesk", "Acesso remoto", false, "Utilitários"),
            new Item("qBittorrent.qBittorrent", "qBittorrent", "Torrent sem anúncios", false, "Utilitários"),
            new Item("VideoLAN.VLC", "VLC", "Toca qualquer vídeo", true, "Mídia"),
            new Item("CodecGuide.K-LiteCodecPack.Standard", "K-Lite Codecs", "Codecs de vídeo", false, "Mídia"),
            new Item("OBSProject.OBSStudio", "OBS Studio", "Gravar tela e fazer live", false, "Mídia"),
            new Item("Discord.Discord", "Discord", "Chat de voz", false, "Comunicação"),
            new Item("Telegram.TelegramDesktop", "Telegram", "Mensagens", false, "Comunicação"),
            new Item("9NKSQGP7F2NH", "WhatsApp", "Mensagens (Microsoft Store)", false, "Comunicação") { Fonte = "msstore" },
            new Item("Zoom.Zoom", "Zoom", "Videochamadas", false, "Comunicação"),
            new Item("Adobe.Acrobat.Reader.64-bit", "Adobe Reader", "Leitor de PDF", true, "Escritório"),
            new Item("TheDocumentFoundation.LibreOffice", "LibreOffice", "Office grátis (Word, Excel...)", false, "Escritório"),
            new Item("Valve.Steam", "Steam", "Loja de jogos", false, "Jogos"),
            new Item("EpicGames.EpicGamesLauncher", "Epic Games", "Loja de jogos", false, "Jogos"),
            new Item("Microsoft.DirectX", "DirectX (completo)", "Bibliotecas para jogos antigos", false, "Jogos"),
            new Item("Microsoft.VCRedist.2015+.x64", "Visual C++ 2015-2022", "Necessário para muitos programas e jogos", true, "Bibliotecas"),
            new Item("Microsoft.DotNet.DesktopRuntime.8", ".NET Desktop 8", "Necessário para alguns programas", false, "Bibliotecas"),
            new Item("Microsoft.VisualStudioCode", "VS Code", "Editor de código", false, "Utilitários"),
        };
    }

    /// <summary>Conjuntos prontos de escolhas (aba Personalizar).</summary>
    public class Preset
    {
        public string Id, Nome, Descricao, Icone;
        public HashSet<string> Otimizacoes, Programas;
        public bool InstalarSozinho;

        /// <summary>Aplica o preset. Conta, senha, nome do PC e edição continuam como o usuário deixou.</summary>
        public void Aplicar(Personalizacao p)
        {
            p.Ativa = true;
            p.PularRequisitos = p.SemInternet = p.PularPrivacidade = p.LoginAutomatico = true;
            p.InstalarProgramasSozinho = InstalarSozinho;
            p.Otimizacoes = new HashSet<string>(Otimizacoes);
            p.Programas = new HashSet<string>(Programas);
        }

        public bool Combina(Personalizacao p)
        {
            return p.Ativa && p.PularRequisitos && p.SemInternet && p.PularPrivacidade && p.LoginAutomatico &&
                   p.InstalarProgramasSozinho == InstalarSozinho && p.Otimizacoes.SetEquals(Otimizacoes) && p.Programas.SetEquals(Programas);
        }
    }

    public static class Presets
    {
        static HashSet<string> S(params string[] ids) { return new HashSet<string>(ids); }
        static IEnumerable<string> Recomendadas { get { return Catalogo.Otimizacoes.Where(o => o.Padrao).Select(o => o.Id); } }
        static IEnumerable<string> ProgBasicos { get { return Catalogo.Programas.Where(o => o.Padrao).Select(o => o.Id); } }

        public static readonly List<Preset> Todos = new List<Preset>
        {
            new Preset
            {
                Id = "basico", Nome = "Básico", Icone = "",
                Descricao = "Windows quase original: só tira propaganda e telemetria. Programas básicos no atalho.",
                Otimizacoes = S("telemetria", "anuncios", "bing", "bitlocker", "semReiniciar", "extensoes"),
                Programas = new HashSet<string>(ProgBasicos),
            },
            new Preset
            {
                Id = "gamer", Nome = "Gamer", Icone = "",
                Descricao = "Recomendadas + desempenho máximo e tema escuro. Steam, Epic, Discord e bibliotecas de jogos.",
                Otimizacoes = new HashSet<string>(Recomendadas.Concat(new[] { "energia", "escuro" })),
                Programas = S("Google.Chrome", "7zip.7zip", "VideoLAN.VLC", "Microsoft.VCRedist.2015+.x64", "Microsoft.DirectX",
                              "Microsoft.DotNet.DesktopRuntime.8", "Valve.Steam", "EpicGames.EpicGamesLauncher", "Discord.Discord"),
            },
            new Preset
            {
                Id = "extremo", Nome = "Extremo", Icone = "",
                Descricao = "TODAS as otimizações, visual do Windows 10 e sem hibernação. Para quem sabe o que está fazendo.",
                Otimizacoes = new HashSet<string>(Catalogo.Otimizacoes.Select(o => o.Id)),
                Programas = new HashSet<string>(ProgBasicos.Concat(new[] { "Notepad++.Notepad++", "Microsoft.PowerToys", "CodecGuide.K-LiteCodecPack.Standard", "Microsoft.DirectX", "Microsoft.DotNet.DesktopRuntime.8" })),
            },
            new Preset
            {
                Id = "naosei", Nome = "Não sei configurar", Icone = "",
                Descricao = "Escolhe tudo por você: ajustes seguros e os programas básicos se instalam sozinhos no 1º login.",
                Otimizacoes = new HashSet<string>(Recomendadas),
                Programas = new HashSet<string>(ProgBasicos),
                InstalarSozinho = true,
            },
        };

        public static Preset Detectar(Personalizacao p) { return Todos.FirstOrDefault(x => x.Combina(p)); }
    }

    /// <summary>Gera o autounattend.xml e os scripts de pós-instalação.</summary>
    public static class GeradorResposta
    {
        public const string PastaPos = "pos-instalacao";

        static string X(string s) { return SecurityElement.Escape(s ?? ""); }
        static string PsStr(string s) { return "'" + (s ?? "").Replace("'", "''") + "'"; }

        const string Comp = "processorArchitecture=\"{ARQ}\" publicKeyToken=\"31bf3856ad364e35\" language=\"neutral\" versionScope=\"nonSxS\"";

        // Os scripts vão DENTRO do próprio arquivo de resposta (<Extensions>), e o primeiro comando da fase
        // "specialize" os extrai do C:\Windows\Panther\unattend.xml (a cópia que o Setup guarda). Assim não
        // dependem de $OEM$, de letra de unidade nem do pendrive continuar ligado.
        public const string PastaScripts = @"C:\Windows\Setup\Scripts\Xerife";
        public const string ComandoExtrair =
            "powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"$x=[xml]::new();$x.Load('C:\\Windows\\Panther\\unattend.xml');" +
            "$b=[scriptblock]::Create($x.unattend.Extensions.ExtractScript);Invoke-Command -ScriptBlock $b -ArgumentList $x\"";
        public const string ScriptExtrair =
@"param([xml]$Documento)
foreach ($f in $Documento.unattend.Extensions.File) {
  $p = [Environment]::ExpandEnvironmentVariables($f.path)
  New-Item -ItemType Directory -Force -Path (Split-Path -Parent $p) | Out-Null
  [IO.File]::WriteAllText($p, $f.InnerText.Trim() + ""`r`n"", (New-Object Text.UTF8Encoding $true))
}";

        static string RodarScript(string nome)
        {
            return "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + PastaScripts + "\\" + nome + "\"";
        }

        public static string Xml(Personalizacao p, InfoIso iso)
        {
            string arq = iso != null && iso.Arquitetura == "ARM64" ? "arm64" : iso != null && iso.Arquitetura == "x86" ? "x86" : "amd64";
            string lang = iso != null && !string.IsNullOrEmpty(iso.Idioma) ? iso.Idioma : "pt-BR";
            string teclado = lang.Equals("pt-BR", StringComparison.OrdinalIgnoreCase) ? "0416:00010416" : lang;
            string c = Comp.Replace("{ARQ}", arq);
            string fuso = "E. South America Standard Time";
            try { fuso = TimeZoneInfo.Local.Id; } catch { }
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            sb.AppendLine("<!-- Criado pelo Xerife PenVirtual (Xerife Tech) -->");
            sb.AppendLine("<unattend xmlns=\"urn:schemas-microsoft-com:unattend\" xmlns:wcm=\"http://schemas.microsoft.com/WMIConfig/2002/State\">");

            // ---------------- windowsPE: idioma, EULA, edição, pular requisitos
            sb.AppendLine("  <settings pass=\"windowsPE\">");
            sb.AppendLine("    <component name=\"Microsoft-Windows-International-Core-WinPE\" " + c + ">");
            sb.AppendLine("      <SetupUILanguage><UILanguage>" + X(lang) + "</UILanguage></SetupUILanguage>");
            sb.AppendLine("      <InputLocale>" + X(teclado) + "</InputLocale><SystemLocale>" + X(lang) + "</SystemLocale><UILanguage>" + X(lang) + "</UILanguage><UserLocale>" + X(lang) + "</UserLocale>");
            sb.AppendLine("    </component>");
            sb.AppendLine("    <component name=\"Microsoft-Windows-Setup\" " + c + ">");
            sb.AppendLine("      <UserData>");
            string chave;
            if (!string.IsNullOrEmpty(p.Edicao) && Personalizacao.ChavesGenericas.TryGetValue(p.Edicao, out chave))
                sb.AppendLine("        <ProductKey><Key>" + chave + "</Key><WillShowUI>OnError</WillShowUI></ProductKey>");
            sb.AppendLine("        <AcceptEula>true</AcceptEula>");
            sb.AppendLine("      </UserData>");
            if (p.PularRequisitos)
            {
                sb.AppendLine("      <RunSynchronous>");
                int i = 1;
                foreach (var v in new[] { "BypassTPMCheck", "BypassSecureBootCheck", "BypassRAMCheck", "BypassStorageCheck", "BypassCPUCheck" })
                    sb.AppendLine("        <RunSynchronousCommand wcm:action=\"add\"><Order>" + (i++) + "</Order><Path>reg.exe add \"HKLM\\SYSTEM\\Setup\\LabConfig\" /v " + v + " /t REG_DWORD /d 1 /f</Path></RunSynchronousCommand>");
                sb.AppendLine("      </RunSynchronous>");
            }
            sb.AppendLine("    </component>");
            sb.AppendLine("  </settings>");

            // ---------------- specialize: nome do PC, fuso, conta local, otimizações do sistema
            sb.AppendLine("  <settings pass=\"specialize\">");
            sb.AppendLine("    <component name=\"Microsoft-Windows-Shell-Setup\" " + c + ">");
            if (!string.IsNullOrWhiteSpace(p.NomePc)) sb.AppendLine("      <ComputerName>" + X(p.NomePc.Trim()) + "</ComputerName>");
            sb.AppendLine("      <TimeZone>" + X(fuso) + "</TimeZone>");
            sb.AppendLine("    </component>");
            sb.AppendLine("    <component name=\"Microsoft-Windows-Deployment\" " + c + ">");
            sb.AppendLine("      <RunSynchronous>");
            int o2 = 1;
            sb.AppendLine("        <RunSynchronousCommand wcm:action=\"add\"><Order>" + (o2++) + "</Order><Path>" + X(ComandoExtrair) + "</Path></RunSynchronousCommand>");
            if (p.SemInternet)
                sb.AppendLine("        <RunSynchronousCommand wcm:action=\"add\"><Order>" + (o2++) + "</Order><Path>reg.exe add \"HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\OOBE\" /v BypassNRO /t REG_DWORD /d 1 /f</Path></RunSynchronousCommand>");
            if (p.Otimizacoes.Contains("bitlocker"))
                sb.AppendLine("        <RunSynchronousCommand wcm:action=\"add\"><Order>" + (o2++) + "</Order><Path>reg.exe add \"HKLM\\SYSTEM\\CurrentControlSet\\Control\\BitLocker\" /v PreventDeviceEncryption /t REG_DWORD /d 1 /f</Path></RunSynchronousCommand>");
            sb.AppendLine("        <RunSynchronousCommand wcm:action=\"add\"><Order>" + (o2++) + "</Order><Path>" + X(RodarScript("especializar.ps1")) + "</Path></RunSynchronousCommand>");
            sb.AppendLine("      </RunSynchronous>");
            sb.AppendLine("    </component>");
            sb.AppendLine("  </settings>");

            // ---------------- oobeSystem: pular telas, login automático, primeiro login
            sb.AppendLine("  <settings pass=\"oobeSystem\">");
            sb.AppendLine("    <component name=\"Microsoft-Windows-International-Core\" " + c + ">");
            sb.AppendLine("      <InputLocale>" + X(teclado) + "</InputLocale><SystemLocale>" + X(lang) + "</SystemLocale><UILanguage>" + X(lang) + "</UILanguage><UserLocale>" + X(lang) + "</UserLocale>");
            sb.AppendLine("    </component>");
            sb.AppendLine("    <component name=\"Microsoft-Windows-Shell-Setup\" " + c + ">");
            sb.AppendLine("      <OOBE>");
            sb.AppendLine("        <HideEULAPage>true</HideEULAPage>");
            sb.AppendLine("        <HideOEMRegistrationScreen>true</HideOEMRegistrationScreen>");
            sb.AppendLine("        <HideOnlineAccountScreens>true</HideOnlineAccountScreens>");
            sb.AppendLine("        <HideLocalAccountScreen>true</HideLocalAccountScreen>");
            sb.AppendLine("        <HideWirelessSetupInOOBE>" + (p.SemInternet ? "true" : "false") + "</HideWirelessSetupInOOBE>");
            if (p.PularPrivacidade) sb.AppendLine("        <ProtectYourPC>3</ProtectYourPC>");
            sb.AppendLine("      </OOBE>");
            if (p.LoginAutomatico)
            {
                sb.AppendLine("      <AutoLogon>");
                sb.AppendLine("        <Username>" + X(p.Usuario.Trim()) + "</Username><Enabled>true</Enabled><LogonCount>1</LogonCount>");
                sb.AppendLine("        <Password><Value>" + X(p.Senha) + "</Value><PlainText>true</PlainText></Password>");
                sb.AppendLine("      </AutoLogon>");
            }
            sb.AppendLine("      <FirstLogonCommands>");
            sb.AppendLine("        <SynchronousCommand wcm:action=\"add\"><Order>1</Order><CommandLine>" + X(RodarScript("primeiro-logon.ps1")) + "</CommandLine><Description>Xerife PenVirtual - ajustes finais</Description><RequiresUserInput>false</RequiresUserInput></SynchronousCommand>");
            sb.AppendLine("      </FirstLogonCommands>");
            sb.AppendLine("    </component>");
            sb.AppendLine("  </settings>");

            // ---------------- scripts embutidos (extraídos pelo ComandoExtrair)
            sb.AppendLine("  <Extensions xmlns=\"urn:xerifetech:penvirtual\">");
            sb.AppendLine("    <ExtractScript>" + X(ScriptExtrair) + "</ExtractScript>");
            var arquivos = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("especializar.ps1", ScriptEspecializar(p)),
                new KeyValuePair<string, string>("primeiro-logon.ps1", ScriptPrimeiroLogon(p)),
            };
            if (p.Programas.Count > 0) arquivos.Add(new KeyValuePair<string, string>("instalar-programas.ps1", ScriptInstalarProgramas(p)));
            foreach (var a in arquivos)
                sb.AppendLine("    <File path=\"" + PastaScripts + "\\" + a.Key + "\">\r\n" + X(a.Value) + "\r\n    </File>");
            sb.AppendLine("  </Extensions>");
            sb.AppendLine("</unattend>");
            return sb.ToString();
        }

        public const string FuncaoR =
@"function RegX([string]$p, [string]$n, $v, [string]$t = 'DWord') {
  $p = $ExecutionContext.InvokeCommand.ExpandString($p)
  try {
    if (-not (Test-Path -LiteralPath $p)) { New-Item -Path $p -Force | Out-Null }
    if ($n -eq '(default)') { Set-Item -LiteralPath $p -Value $v -Force }
    else { New-ItemProperty -LiteralPath $p -Name $n -Value $v -PropertyType $t -Force | Out-Null }
  } catch { Write-Output ('falhou: ' + $p + ' ' + $n + ' - ' + $_.Exception.Message) }
}
";

        public static string ScriptEspecializar(Personalizacao p)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Xerife PenVirtual - roda como SYSTEM na fase 'specialize' (antes da tela de boas-vindas)");
            sb.AppendLine("$ErrorActionPreference = 'Continue'"); sb.AppendLine("try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch {}");
            sb.AppendLine("$destino = Join-Path $env:WINDIR 'Setup\\Scripts\\Xerife'");
            sb.AppendLine("New-Item -ItemType Directory -Force -Path $destino | Out-Null");
            sb.AppendLine("Start-Transcript -Path (Join-Path $destino 'especializar.log') -Append | Out-Null");
            sb.AppendLine("$origem = Split-Path -Parent $MyInvocation.MyCommand.Path");
            sb.AppendLine("if ($origem -ne $destino) { Copy-Item -Path (Join-Path $origem '*') -Destination $destino -Recurse -Force -ErrorAction SilentlyContinue }");
            sb.Append(FuncaoR);
            sb.AppendLine();
            sb.AppendLine("# ---- conta local (administrador)");
            sb.AppendLine("$u = " + PsStr(p.Usuario.Trim()));
            sb.AppendLine("$s = " + PsStr(p.Senha ?? ""));
            sb.AppendLine(
@"if (-not (Get-LocalUser -Name $u -ErrorAction SilentlyContinue)) {
  try {
    if ($s) { New-LocalUser -Name $u -FullName $u -Password (ConvertTo-SecureString $s -AsPlainText -Force) -PasswordNeverExpires -AccountNeverExpires -ErrorAction Stop | Out-Null }
    else { New-LocalUser -Name $u -FullName $u -NoPassword -AccountNeverExpires -ErrorAction Stop | Out-Null; Set-LocalUser -Name $u -PasswordNeverExpires $true }
  } catch { net.exe user $u $s /add /y | Out-Null }
}
try { Add-LocalGroupMember -SID 'S-1-5-32-544' -Member $u -ErrorAction Stop } catch {
  $g = (New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')).Translate([System.Security.Principal.NTAccount]).Value.Split('\')[-1]
  net.exe localgroup $g $u /add | Out-Null
}
Write-Output ('conta criada: ' + $u)
");
            var sel = Catalogo.Otimizacoes.Where(o => p.Otimizacoes.Contains(o.Id)).ToList();
            sb.AppendLine("# ---- otimizações do sistema");
            foreach (var o in sel.Where(o => o.Maquina.Length > 0))
            {
                sb.AppendLine("Write-Output '>> " + o.Nome.Replace("'", "''") + "'");
                sb.AppendLine(o.Maquina);
            }
            var usr = sel.Where(o => o.Usuario.Length > 0).ToList();
            if (usr.Count > 0)
            {
                sb.AppendLine("# ---- otimizações do usuário (vão para o perfil padrão: valem para toda conta nova)");
                sb.AppendLine("reg.exe load 'HKU\\XerifeDef' (Join-Path $env:SystemDrive 'Users\\Default\\NTUSER.DAT') | Out-Null");
                sb.AppendLine("$H = 'Registry::HKEY_USERS\\XerifeDef'");
                foreach (var o in usr) sb.AppendLine(o.Usuario);
                sb.AppendLine("[GC]::Collect(); Start-Sleep -Milliseconds 500");
                sb.AppendLine("reg.exe unload 'HKU\\XerifeDef' | Out-Null");
            }
            sb.AppendLine("Stop-Transcript | Out-Null");
            return sb.ToString();
        }

        public static string ScriptPrimeiroLogon(Personalizacao p)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Xerife PenVirtual - roda no primeiro login (como administrador)");
            sb.AppendLine("$ErrorActionPreference = 'Continue'"); sb.AppendLine("try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch {}");
            sb.AppendLine("$pasta = Join-Path $env:WINDIR 'Setup\\Scripts\\Xerife'");
            sb.AppendLine("if (-not (Test-Path $pasta)) { $pasta = Split-Path -Parent $MyInvocation.MyCommand.Path }");
            sb.AppendLine("Start-Transcript -Path (Join-Path $env:TEMP 'xerife-primeiro-logon.log') -Append | Out-Null");
            sb.Append(FuncaoR);
            sb.AppendLine("$H = 'HKCU:'");
            var sel = Catalogo.Otimizacoes.Where(o => p.Otimizacoes.Contains(o.Id)).ToList();
            foreach (var o in sel.Where(o => o.Usuario.Length > 0)) sb.AppendLine(o.Usuario);
            foreach (var o in sel.Where(o => o.PrimeiroLogon.Length > 0))
            {
                sb.AppendLine("Write-Output '>> " + o.Nome.Replace("'", "''") + "'");
                sb.AppendLine(o.PrimeiroLogon);
            }
            sb.AppendLine("# ---- apaga a senha que ficou no script da conta");
            sb.AppendLine(
@"foreach ($f in @((Join-Path $pasta 'especializar.ps1')) + @(Get-PSDrive -PSProvider FileSystem | ForEach-Object { Join-Path $_.Root 'XerifePenVirtual\pos-instalacao\especializar.ps1' })) {
  if (Test-Path -LiteralPath $f) { try { (Get-Content -LiteralPath $f) -replace '^\$s = .*$', ""`$s = ''"" | Set-Content -LiteralPath $f -Encoding UTF8 } catch {} }
}
# a cópia do arquivo de resposta guardada pelo Windows também tem os scripts (e a senha): apaga
Remove-Item -LiteralPath (Join-Path $env:WINDIR 'Panther\unattend.xml'), (Join-Path $env:WINDIR 'Panther\unattend-original.xml') -Force -ErrorAction SilentlyContinue");
            if (p.Programas.Count > 0)
            {
                sb.AppendLine("# ---- atalho 'Instalar Programas' na área de trabalho");
                sb.AppendLine(
@"$alvo = Join-Path $pasta 'instalar-programas.ps1'
try {
  $ws = New-Object -ComObject WScript.Shell
  $lnk = $ws.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'Instalar Programas (Xerife).lnk'))
  $lnk.TargetPath = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
  $lnk.Arguments = '-NoProfile -ExecutionPolicy Bypass -File ""' + $alvo + '""'
  $lnk.IconLocation = Join-Path $env:WINDIR 'System32\imageres.dll,-5323'
  $lnk.Description = 'Instala os programas escolhidos no Xerife PenVirtual'
  $lnk.Save()
} catch { Write-Output ('atalho: ' + $_) }");
                if (p.InstalarProgramasSozinho)
                    sb.AppendLine("Start-Process -FilePath (Join-Path $env:WINDIR 'System32\\WindowsPowerShell\\v1.0\\powershell.exe') -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File \"' + $alvo + '\"')");
            }
            sb.AppendLine("# reinicia o Explorer para aplicar o visual");
            sb.AppendLine("Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("Stop-Transcript | Out-Null");
            return sb.ToString();
        }

        public static string ScriptInstalarProgramas(Personalizacao p)
        {
            var progs = Catalogo.Programas.Where(x => p.Programas.Contains(x.Id)).ToList();
            var sb = new StringBuilder();
            sb.AppendLine("# Xerife PenVirtual - instala os programas escolhidos com o winget");
            sb.AppendLine("$apps = @(");
            sb.AppendLine(string.Join(",\r\n", progs.Select(a => "  @{ Id = " + PsStr(a.Id) + "; Nome = " + PsStr(a.Nome) + "; Fonte = " + PsStr(a.Fonte) + " }")));
            sb.AppendLine(")");
            sb.AppendLine(
@"$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
  Start-Process -FilePath 'powershell.exe' -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File ""' + $PSCommandPath + '""') -Verb RunAs
  exit
}
$Host.UI.RawUI.WindowTitle = 'Xerife PenVirtual - Instalando programas'
try { $Host.UI.RawUI.BackgroundColor = 'Black'; Clear-Host } catch {}
Write-Host ''
Write-Host '  XERIFE PENVIRTUAL  -  Instalando seus programas' -ForegroundColor Green
Write-Host ('  ' + $apps.Count + ' programa(s). Pode deixar rodando, e so esperar.') -ForegroundColor Gray
Write-Host ''

# 1) internet
for ($i = 0; $i -lt 120; $i++) {
  try { $null = [System.Net.Dns]::GetHostEntry('cdn.winget.microsoft.com'); break } catch {}
  if ($i -eq 0) { Write-Host '  Esperando a internet conectar (Wi-Fi ou cabo)...' -ForegroundColor Yellow }
  Start-Sleep -Seconds 5
}

# 2) winget
function Achar-Winget {
  $c = Get-Command winget.exe -ErrorAction SilentlyContinue
  if ($c) { return $c.Source }
  $p = Get-ChildItem (Join-Path $env:ProgramFiles 'WindowsApps\Microsoft.DesktopAppInstaller_*_8wekyb3d8bbwe\winget.exe') -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
  if ($p) { return $p.FullName }
  return $null
}
$w = Achar-Winget
if (-not $w) {
  Write-Host '  Preparando o winget (primeira vez)...' -ForegroundColor Yellow
  try { Add-AppxPackage -RegisterByFamilyName -MainPackage Microsoft.DesktopAppInstaller_8wekyb3d8bbwe -ErrorAction Stop } catch {}
  for ($i = 0; $i -lt 24 -and -not $w; $i++) { Start-Sleep -Seconds 5; $w = Achar-Winget }
}
if (-not $w) {
  try {
    $tmp = Join-Path $env:TEMP 'winget.msixbundle'
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri 'https://aka.ms/getwinget' -OutFile $tmp -UseBasicParsing
    Add-AppxPackage -Path $tmp -ErrorAction Stop
  } catch { Write-Host ('  Nao consegui baixar o winget: ' + $_.Exception.Message) -ForegroundColor Red }
  $w = Achar-Winget
}
if (-not $w) {
  Write-Host '  O winget nao esta disponivel. Atualize o ""Instalador de Aplicativo"" na Microsoft Store e rode este atalho de novo.' -ForegroundColor Red
  Read-Host '  Enter para fechar'; exit 1
}
& $w source update --disable-interactivity 2>&1 | Out-Null

# 3) instalar
$ok = @(); $falhou = @(); $n = 0
foreach ($a in $apps) {
  $n++
  Write-Host ('  [' + $n + '/' + $apps.Count + '] ' + $a.Nome + '...') -ForegroundColor Cyan -NoNewline
  & $w install --id $a.Id --exact --source $a.Fonte --silent --accept-package-agreements --accept-source-agreements --disable-interactivity 2>&1 | Out-Null
  $c = $LASTEXITCODE
  if ($c -eq 0 -or $c -eq -1978335189 -or $c -eq -1978335135 -or $c -eq -1978334963) { Write-Host ' ok' -ForegroundColor Green; $ok += $a.Nome }
  else { Write-Host (' falhou (codigo ' + $c + ')') -ForegroundColor Red; $falhou += $a.Nome }
}
Write-Host ''
Write-Host ('  Pronto! ' + $ok.Count + ' instalado(s).') -ForegroundColor Green
if ($falhou.Count -gt 0) { Write-Host ('  Nao instalou: ' + ($falhou -join ', ') + '. Rode o atalho de novo para tentar outra vez.') -ForegroundColor Yellow }
Write-Host ''
Write-Host '  Criado por Xerife Tech' -ForegroundColor DarkGray
Read-Host '  Enter para fechar'");
            return sb.ToString();
        }

        /// <summary>Grava tudo na raiz do pendrive virtual. Retorna o caminho do autounattend.xml.</summary>
        public static string GravarTudo(string raiz, Personalizacao p, InfoIso iso)
        {
            var bom = new UTF8Encoding(true);
            string xml = Xml(p, iso);
            string pos = Path.Combine(raiz, Motor.PastaFerramenta, PastaPos);
            string oem = Path.Combine(raiz, @"sources\$OEM$\$$\Setup\Scripts\Xerife");
            foreach (var pasta in new[] { pos, oem })
            {
                Directory.CreateDirectory(pasta);
                File.WriteAllText(Path.Combine(pasta, "especializar.ps1"), ScriptEspecializar(p), bom);
                File.WriteAllText(Path.Combine(pasta, "primeiro-logon.ps1"), ScriptPrimeiroLogon(p), bom);
                if (p.Programas.Count > 0) File.WriteAllText(Path.Combine(pasta, "instalar-programas.ps1"), ScriptInstalarProgramas(p), bom);
            }
            File.WriteAllText(Path.Combine(raiz, "autounattend.xml"), xml, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(raiz, @"sources\autounattend.xml"), xml, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(pos, "autounattend.xml"), xml, new UTF8Encoding(false));
            return Path.Combine(raiz, "autounattend.xml");
        }
    }
}
