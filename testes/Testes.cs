using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Xml;
using PenVirtual;

/// <summary>
/// Testes do Xerife PenVirtual.
///   Testes.exe            -> testes simulados (não mexem em nada)
///   Testes.exe --vhd      -> teste REAL num disco virtual VHDX (precisa de administrador; o C: não é tocado)
/// </summary>
static class Testes
{
    static int ok, falhas;
    static StreamWriter rel;
    static string pasta;

    static void T(string nome, bool cond, string det = "")
    {
        if (cond) ok++; else falhas++;
        string l = (cond ? "  [OK]    " : "  [FALHOU] ") + nome + (det != "" ? "  (" + det + ")" : "");
        Console.ForegroundColor = cond ? ConsoleColor.Green : ConsoleColor.Red;
        Console.WriteLine(l);
        Console.ResetColor();
        rel.WriteLine(l);
        rel.Flush();
    }

    static void Secao(string s)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("\n== " + s);
        Console.ResetColor();
        rel.WriteLine("\n== " + s);
    }

    static void Ex(string nome, Action a, Func<Exception, bool> esperado = null)
    {
        try { a(); T(nome, esperado == null, esperado != null ? "não deu erro" : ""); }
        catch (Exception e) { T(nome, esperado != null && esperado(e), e.GetType().Name + ": " + e.Message); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        pasta = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "xpv-testes");
        Directory.CreateDirectory(pasta);
        if (args.Length > 0 && args[0] == "--gerar")
        {
            // Testes.exe --gerar <pasta> [usuario] : arquivo de resposta com TODAS as otimizações e os programas básicos
            var pg = new Personalizacao { Usuario = args.Length > 2 ? args[2] : "Usuario", Senha = "", Edicao = "" };
            pg.Otimizacoes = new HashSet<string>(Catalogo.Otimizacoes.Select(o => o.Id));
            string erro = pg.Validar();
            if (erro != null) { Console.WriteLine("ERRO: " + erro); return 2; }
            var isoInfo = new InfoIso { Arquitetura = "x64", Idioma = "pt-BR" };
            string x = GeradorResposta.Xml(pg, isoInfo);
            File.WriteAllText(Path.Combine(pasta, "autounattend.xml"), x, new UTF8Encoding(false));
            Console.WriteLine("ok: " + Path.Combine(pasta, "autounattend.xml") + " | otimizações: " + pg.Otimizacoes.Count + " | programas: " + string.Join(", ", Catalogo.Programas.Where(c => pg.Programas.Contains(c.Id)).Select(c => c.Nome)));
            return 0;
        }
        bool vhd = args.Length > 0 && args[0] == "--vhd";
        string arqRel = Path.Combine(pasta, vhd ? "relatorio-vhd.txt" : "relatorio-simulado.txt");
        using (rel = new StreamWriter(arqRel, false, new UTF8Encoding(true)))
        {
            rel.WriteLine("Xerife PenVirtual - testes " + (vhd ? "REAIS em disco virtual (VHDX)" : "simulados") + " - " + DateTime.Now);
            try
            {
                if (vhd) TestesVhd(); else TestesSimulados();
            }
            catch (Exception e) { T("execução sem exceção", false, e.ToString()); }
            rel.WriteLine("\nRESULTADO: " + ok + " passaram, " + falhas + " falharam");
        }
        Console.WriteLine("\nRESULTADO: " + ok + " passaram, " + falhas + " falharam  -> " + arqRel);
        return falhas == 0 ? 0 : 1;
    }

    // ==================================================================================== ISO falsa
    static string IsoPasta(string nome, bool arm = false, bool semBoot = false)
    {
        string r = Path.Combine(pasta, nome);
        if (Directory.Exists(r)) Directory.Delete(r, true);
        foreach (var d in new[] { "boot", "efi\\boot", "sources\\pt-br" }) Directory.CreateDirectory(Path.Combine(r, d));
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(r, "setup.exe"));
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(r, "sources\\setup.exe"));
        Escrever(Path.Combine(r, "boot\\boot.sdi"), 3 * 1024 * 1024, 1);
        Escrever(Path.Combine(r, arm ? "efi\\boot\\bootaa64.efi" : "efi\\boot\\bootx64.efi"), 1500000, 2);
        if (!semBoot) Escrever(Path.Combine(r, "sources\\boot.wim"), 8 * 1024 * 1024, 3);
        Escrever(Path.Combine(r, "sources\\install.wim"), 40 * 1024 * 1024, 4);
        Escrever(Path.Combine(r, "sources\\pt-br\\setup.exe.mui"), 50000, 5);
        return r;
    }

    static void Escrever(string f, int tam, int semente)
    {
        var b = new byte[tam];
        new Random(semente).NextBytes(b);
        File.WriteAllBytes(f, b);
    }

    // ==================================================================================== SIMULADOS
    static void TestesSimulados()
    {
        Secao("Leitura das respostas do bcdedit (pt-BR e inglês)");
        T("GUID em pt-BR", Util.AchaGuid("A entrada {1b2c3d4e-0000-1111-2222-333344445555} foi criada com êxito.") == "{1b2c3d4e-0000-1111-2222-333344445555}");
        T("GUID em inglês", Util.AchaGuid("The entry {ABCDEF01-0000-1111-2222-333344445555} was successfully created.") == "{abcdef01-0000-1111-2222-333344445555}");
        T("sem GUID devolve null", Util.AchaGuid("Acesso negado.") == null);
        T("timeout em pt-BR", Util.LerTimeout("identificador           {bootmgr}\ndevice                  partition=\\Device\\HarddiskVolume1\ntimeout                 30\n") == 30);
        T("timeout com nome traduzido", Util.LerTimeout("identificador           {bootmgr}\nlocale                  pt-BR\nTempo limite            5\n") == 5);
        T("sem timeout = null", Util.LerTimeout("identificador {bootmgr}\n") == null);

        Secao("Análise da ISO");
        var ops = new OpsSimulada { Velocidade = 0 };
        var m = new Motor(ops);
        var iso = m.AnalisarIso(IsoPasta("iso-ok"));
        T("ISO boa é válida", iso.Valida, string.Join("; ", iso.Problemas));
        T("detecta x64", iso.Arquitetura == "x64");
        T("detecta install.wim", iso.ArquivoInstalacao == "install.wim");
        T("detecta idioma pt-BR", iso.Idioma == "pt-BR", iso.Idioma);
        T("lê o build do setup.exe", iso.Build > 7000, iso.Build.ToString());
        {
            // ISO pt-BR real traz também ca-es, eu-es, gl-es (pacotes parciais) antes de pt-BR em ordem alfabética
            string r1 = Path.Combine(pasta, "iso-idioma");
            foreach (var d in new[] { "ca-es", "eu-es", "gl-es", "pt-BR" }) { Directory.CreateDirectory(Path.Combine(r1, "sources", d)); File.WriteAllText(Path.Combine(r1, "sources", d, "x.dll"), "x"); }
            File.WriteAllText(Path.Combine(r1, "sources", "lang.ini"), "[Available UI Languages]\r\npt-br = 3\r\n\r\n[Fallback Languages]\r\npt-br = en-us\r\n");
            T("idioma vem do lang.ini (não da 1ª pasta ca-es)", Util.IdiomaDaIso(r1) == "pt-BR", Util.IdiomaDaIso(r1));
            File.Delete(Path.Combine(r1, "sources", "lang.ini"));
            File.WriteAllText(Path.Combine(r1, "sources", "pt-BR", "setup.exe.mui"), "x");
            T("sem lang.ini usa a pasta com setup.exe.mui", Util.IdiomaDaIso(r1) == "pt-BR", Util.IdiomaDaIso(r1));
        }
        T("soma o tamanho", iso.Bytes > 50L * 1024 * 1024, Util.Tam(iso.Bytes));
        var isoRuim = m.AnalisarIso(IsoPasta("iso-sem-boot", semBoot: true));
        T("ISO sem boot.wim é recusada", !isoRuim.Valida && isoRuim.Problemas[0].Contains("boot.wim"));
        T("ISO inexistente é recusada", !m.AnalisarIso(Path.Combine(pasta, "nao-existe.iso")).Valida);
        var isoArm = m.AnalisarIso(IsoPasta("iso-arm", arm: true));
        T("detecta ARM64", isoArm.Arquitetura == "ARM64");
        long t;
        Ex("ISO ARM64 em PC x64 é bloqueada", () => m.Validar(new Opcoes(), isoArm, ops.Volume('C'), out t), e => e is ErroAmigavel && e.Message.Contains("ARM64"));

        Secao("Validação da unidade");
        T("10 GB de pendrive para ISO pequena", m.TamanhoNecessario(iso, 10) == 10 * Util.GB);
        var isoGrande = new InfoIso { Bytes = 10L * Util.GB + 100 * Util.MB };
        T("ISO grande aumenta o pendrive", m.TamanhoNecessario(isoGrande, 10) == 11 * Util.GB);
        var cheio = new OpsSimulada(475 * Util.GB) { Velocidade = 0, Usado = 470 * Util.GB };
        Ex("disco cheio é recusado", () => new Motor(cheio).Validar(new Opcoes(), iso, cheio.Volume('C'), out t), e => e is ErroAmigavel);
        var mbr = new OpsSimulada { Velocidade = 0, Estilo = "MBR" };
        Ex("MBR com 4 partições é recusado", () => new Motor(mbr).Validar(new Opcoes(), iso, mbr.Volume('C'), out t), e => e is ErroAmigavel && e.Message.Contains("MBR"));
        var bl = new OpsSimulada { Velocidade = 0, BitLocker = true };
        var avisos = new Motor(bl).Validar(new Opcoes(), iso, bl.Volume('C'), out t);
        T("BitLocker gera aviso (não bloqueia)", avisos.Any(a => a.Contains("BitLocker")));

        Secao("Criar pendrive virtual (UEFI, simulado)");
        var pers = new Personalizacao { Usuario = "Teste" };
        var s1 = new OpsSimulada { Velocidade = 0 }; s1.RestosAtualizacao.Add(@"C:\$WINDOWS.~BT");
        long cAntes = s1.Disco.First(p => p.Letra == 'C').Tamanho;
        var m1 = new Motor(s1);
        var etapas = new List<string>(); var logCriar = new List<string>();
        m1.Etapa += (i, n) => etapas.Add(i + ":" + n); m1.Log += (msg, nv) => logCriar.Add(msg);
        Ex("criar sem erro", () => m1.Criar(new Opcoes { Iso = Path.Combine(pasta, "iso-ok"), Personalizacao = pers }, CancellationToken.None));
        var c = s1.Disco.First(p => p.Letra == 'C');
        var pv = s1.Disco.FirstOrDefault(p => p.Tipo == "PenVirtual");
        T("C: diminuiu exatamente 10 GB", c.Tamanho == cAntes - 10 * Util.GB, Util.Tam(cAntes) + " -> " + Util.Tam(c.Tamanho));
        T("partição do pendrive existe", pv != null);
        T("pendrive tem 10 GB", pv != null && pv.Tamanho == 10 * Util.GB);
        T("pendrive fica colado depois do C:", pv != null && pv.Offset == c.Fim);
        T("partição de recuperação intacta", s1.Disco.Any(p => p.Tipo == "Recovery" && p.Offset == c.Offset + cAntes));
        T("apaga restos de atualização do Windows Update antes do boot", s1.RestosAtualizacao.Count == 0 && logCriar.Any(x => x.Contains("$WINDOWS.~BT")), string.Join(" | ", logCriar.Where(x => x.Contains("atualiza"))));
        T("8 etapas concluídas", Enumerable.Range(0, 8).All(i => etapas.Contains(i + ":Ok")), string.Join(",", etapas));
        string bcd = string.Join("\n", s1.ComandosBcd);
        T("cria o dispositivo ramdisk", bcd.Contains("/create /d " + Motor.MarcaDispositivo + " /device"));
        T("aponta o boot.sdi", bcd.Contains("ramdisksdipath \\boot\\boot.sdi") && bcd.Contains("ramdisksdidevice partition=P:"));
        T("entrada chama \"Instalação do Windows\"", bcd.Contains("/create /d Instalação do Windows /application osloader"));
        T("usa o boot.wim do pendrive", bcd.Contains("device ramdisk=[P:]\\sources\\boot.wim,{") && bcd.Contains("osdevice ramdisk=[P:]\\sources\\boot.wim,{"));
        T("UEFI usa winload.efi", bcd.Contains("path \\windows\\system32\\boot\\winload.efi"));
        T("modo WinPE ligado", bcd.Contains("winpe yes"));
        T("NÃO força o próximo reinício (sem bootsequence, igual ao winboot)", !bcd.Contains("/bootsequence"));
        T("entra no fim do menu de boot com 30 segundos", bcd.Contains("/displayorder {") && bcd.Contains("/addlast") && bcd.Contains("/timeout 30"));
        T("faz cópia do boot antes", bcd.Contains("/export"));
        T("2 objetos no BCD", s1.EntradasBcd.Count == 2);
        T("estado guarda os GUIDs", m1.UltimoEstado != null && m1.UltimoEstado.ContainsKey("guidOs") && m1.UltimoEstado.ContainsKey("guidDev"));

        Secao("Remover pendrive virtual (simulado)");
        var info = new InfoPenVirtual { Letra = 'P', Raiz = "P:\\", Estado = m1.UltimoEstado };
        Ex("remover sem erro", () => m1.Remover(info, null));
        c = s1.Disco.First(p => p.Letra == 'C');
        T("partição do pendrive sumiu", !s1.Disco.Any(p => p.Tipo == "PenVirtual"));
        T("C: voltou ao tamanho original", c.Tamanho == cAntes, Util.Tam(c.Tamanho));
        T("entradas do BCD apagadas", s1.EntradasBcd.Count == 0);
        T("remoção devolve o tempo do menu", s1.ComandosBcd.Any(x => x.Contains("/timeout")));

        Secao("BIOS (Legacy)");
        var s2 = new OpsSimulada(475 * Util.GB, uefi: false) { Velocidade = 0 };
        Ex("criar em BIOS sem erro", () => new Motor(s2).Criar(new Opcoes { Iso = Path.Combine(pasta, "iso-ok") }, CancellationToken.None));
        T("BIOS usa winload.exe", s2.ComandosBcd.Any(x => x.Contains("path \\windows\\system32\\boot\\winload.exe")));

        Secao("Se der erro no meio, desfaz tudo");
        foreach (var etapa in new[] { "verificar", "backup", "diminuir", "particao", "copia", "resposta", "ferramenta", "boot" })
        {
            var s = new OpsSimulada { Velocidade = 0 };
            long antes = s.Disco.First(p => p.Letra == 'C').Tamanho;
            int partes = s.Disco.Count;
            bool erro = false;
            try { new Motor(s).Criar(new Opcoes { Iso = Path.Combine(pasta, "iso-ok"), FalharEm = etapa, Personalizacao = pers }, CancellationToken.None); }
            catch (ErroAmigavel) { erro = true; }
            T("falha em \"" + etapa + "\": PC volta ao original", erro && s.Disco.First(p => p.Letra == 'C').Tamanho == antes && s.Disco.Count == partes && s.EntradasBcd.Count == 0,
              "C=" + Util.Tam(s.Disco.First(p => p.Letra == 'C').Tamanho) + ", partições=" + s.Disco.Count + ", bcd=" + s.EntradasBcd.Count);
        }

        Secao("Cancelar no meio da cópia");
        {
            var s = new OpsSimulada { Velocidade = 0.05 };
            long antes = s.Disco.First(p => p.Letra == 'C').Tamanho;
            var cts = new CancellationTokenSource();
            var mm = new Motor(s);
            mm.Progresso += (v, txt) => { if (v > 0.3) cts.Cancel(); };
            bool cancelou = false;
            try { mm.Criar(new Opcoes { Iso = Path.Combine(pasta, "iso-ok") }, cts.Token); }
            catch (OperationCanceledException) { cancelou = true; }
            T("cancelamento é aceito", cancelou);
            T("após cancelar, C: volta ao original", s.Disco.First(p => p.Letra == 'C').Tamanho == antes && !s.Disco.Any(p => p.Tipo == "PenVirtual"));
        }

        Secao("Arquivo de resposta (autounattend.xml)");
        var p2 = new Personalizacao { Usuario = "Maria", Senha = "s3nh@<&>\"'", NomePc = "PC-MARIA", Edicao = "Pro", InstalarProgramasSozinho = true };
        p2.Otimizacoes = new HashSet<string>(Catalogo.Otimizacoes.Select(o => o.Id));
        p2.Programas = new HashSet<string>(Catalogo.Programas.Select(o => o.Id));
        string xml = GeradorResposta.Xml(p2, iso);
        var doc = new XmlDocument();
        Ex("XML é válido (bem formado)", () => doc.LoadXml(xml));
        var ns = new XmlNamespaceManager(doc.NameTable); ns.AddNamespace("u", "urn:schemas-microsoft-com:unattend");
        T("3 fases: windowsPE, specialize, oobeSystem", doc.SelectNodes("//u:settings", ns).Count == 3);
        T("idioma da instalação pt-BR", doc.SelectSingleNode("//u:SetupUILanguage/u:UILanguage", ns).InnerText == "pt-BR");
        T("teclado ABNT2", doc.SelectSingleNode("//u:settings[@pass='windowsPE']//u:InputLocale", ns).InnerText == "0416:00010416");
        T("aceita a licença", doc.SelectSingleNode("//u:AcceptEula", ns).InnerText == "true");
        T("chave genérica do Pro", doc.SelectSingleNode("//u:ProductKey/u:Key", ns).InnerText == "VK7JG-NPHTM-C97JM-9MPGT-3V66T");
        T("pula TPM/SecureBoot/RAM/CPU/disco", new[] { "BypassTPMCheck", "BypassSecureBootCheck", "BypassRAMCheck", "BypassCPUCheck", "BypassStorageCheck" }.All(b => xml.Contains(b)));
        T("sem exigir internet (BypassNRO)", xml.Contains("BypassNRO"));
        T("não criptografa sozinho", xml.Contains("PreventDeviceEncryption"));
        T("esconde telas de conta online", doc.SelectSingleNode("//u:HideOnlineAccountScreens", ns).InnerText == "true");
        T("privacidade pulada (ProtectYourPC 3)", doc.SelectSingleNode("//u:ProtectYourPC", ns).InnerText == "3");
        T("nome do PC", doc.SelectSingleNode("//u:ComputerName", ns).InnerText == "PC-MARIA");
        T("login automático com a conta", doc.SelectSingleNode("//u:AutoLogon/u:Username", ns).InnerText == "Maria");
        T("senha com símbolos fica certa no XML", doc.SelectSingleNode("//u:AutoLogon/u:Password/u:Value", ns).InnerText == "s3nh@<&>\"'");
        T("roda o script no primeiro login", doc.SelectSingleNode("//u:FirstLogonCommands//u:CommandLine", ns).InnerText.Contains("primeiro-logon.ps1"));
        T("arquitetura amd64 nos componentes", doc.SelectNodes("//u:component[@processorArchitecture='amd64']", ns).Count == 6);
        var p3 = new Personalizacao { Usuario = "Ze", PularRequisitos = false, SemInternet = false, Edicao = "" };
        string xml3 = GeradorResposta.Xml(p3, iso);
        T("opções desligadas não entram", !xml3.Contains("BypassTPMCheck") && !xml3.Contains("BypassNRO") && !xml3.Contains("<ProductKey>"));
        T("XML com tudo desligado é válido", Valido(xml3));

        Secao("Partida do instalador (evita \"Parece que você iniciou uma atualização\")");
        {
            string cmd = Motor.TextoPartida(), ini = Motor.TextoWinpeshl();
            T("winpeshl.ini abre o script de partida", ini.StartsWith("[LaunchApps]") && ini.Contains(Motor.ArquivoPartida));
            T("script de partida é só ASCII", cmd.All(ch => ch < 128));
            T("script abre X:\\sources\\setup.exe e espera", cmd.Contains("start \"\" /wait X:\\sources\\setup.exe") && cmd.Contains("wpeutil reboot"));
            // roda o script de verdade numa unidade falsa (subst) com resto de atualização e o pendrive virtual
            string u = Path.Combine(pasta, "partida-unidade"), xdir = Path.Combine(pasta, "partida-x");
            if (Directory.Exists(u)) Directory.Delete(u, true);
            Directory.CreateDirectory(Path.Combine(u, @"$WINDOWS.~BT\Sources\Panther")); Directory.CreateDirectory(Path.Combine(u, @"$Windows.~WS\Sources"));
            Directory.CreateDirectory(xdir);
            File.WriteAllText(Path.Combine(u, "PENVIRTUAL.TAG"), "x"); File.WriteAllText(Path.Combine(u, "autounattend.xml"), "<resposta/>");
            char livre = "QRSTUVWYZ".First(c => !Directory.Exists(c + ":\\"));
            Rodar(OpsReal.Sys("subst.exe"), livre + ": \"" + u + "\"");
            try
            {
                string teste = cmd.Replace("wpeinit\r\n", "").Replace("start \"\" /wait X:\\sources\\setup.exe", "echo setup").Replace("wpeutil reboot", "echo fim")
                                  .Replace("X:\\autounattend.xml", "\"" + xdir + "\\autounattend.xml\"").Replace("C D E F G H I J K L M N O P Q R S T U V W Y Z", livre.ToString());
                string arq = Path.Combine(pasta, "partida-teste.cmd"); File.WriteAllText(arq, teste, Encoding.ASCII);
                string saida = Rodar(OpsReal.Sys("cmd.exe"), "/c \"" + arq + "\"");
                T("pasta $WINDOWS.~BT\\Sources sai do caminho", !Directory.Exists(livre + @":\$WINDOWS.~BT") && Directory.Exists(livre + @":\$WINDOWS.~BT-xpv-antigo\Sources\Panther"), saida);
                T("pasta $Windows.~WS\\Sources sai do caminho", !Directory.Exists(livre + @":\$Windows.~WS") && Directory.Exists(livre + @":\$Windows.~WS-xpv-antigo"));
                T("arquivo de resposta da raiz vai para X:\\", File.Exists(Path.Combine(xdir, "autounattend.xml")) && File.ReadAllText(Path.Combine(xdir, "autounattend.xml")).Contains("<resposta/>"));
                T("chega a abrir o instalador", saida.Contains("setup") && saida.Contains("fim"), saida);
                // 2ª vez (pasta antiga já existe e aparece outra pendente): continua funcionando
                Directory.CreateDirectory(Path.Combine(u, @"$WINDOWS.~BT\Sources"));
                Rodar(OpsReal.Sys("cmd.exe"), "/c \"" + arq + "\"");
                T("funciona de novo com resto antigo já renomeado", !Directory.Exists(livre + @":\$WINDOWS.~BT"));
                // 3) Instalação pela metade (PC voltou ao instalador no reinício do meio): NÃO abre o instalador,
                //    NÃO mexe no $WINDOWS.~BT da instalação e manda o boot para o Windows novo.
                Directory.CreateDirectory(Path.Combine(u, @"Windows\System32\config")); File.WriteAllText(Path.Combine(u, @"Windows\System32\config\SYSTEM"), "x");
                Directory.CreateDirectory(Path.Combine(u, @"$WINDOWS.~BT\Sources\Panther"));
                string meio = teste.Replace("call :verificar %%d", "set \"XPV_CONT=%%d\"").Replace("bcdboot ", "echo BCDBOOT ").Replace("bcdedit ", "echo BCDEDIT ").Replace(" >nul 2>&1\r\n", "\r\n");
                File.WriteAllText(arq, meio, Encoding.ASCII);
                string s3 = Rodar(OpsReal.Sys("cmd.exe"), "/c \"" + arq + "\"");
                T("instalação pela metade: segue para o Windows novo (bcdboot)", s3.Contains("BCDBOOT " + livre + ":\\Windows") && s3.Contains("fim"), s3);
                T("instalação pela metade: NÃO abre o instalador de novo", !s3.Contains("setup\r\n") && !s3.Split('\n').Any(l => l.Trim() == "setup"), s3);
                T("instalação pela metade: não mexe no $WINDOWS.~BT dela", Directory.Exists(livre + @":\$WINDOWS.~BT\Sources\Panther"));
                T("instalação pela metade: apaga reinício forçado antigo", s3.Contains("BCDEDIT /deletevalue {bootmgr} bootsequence"));
                T("script detecta instalação pela metade pelo registro", cmd.Contains("SystemSetupInProgress") && cmd.Contains("OOBEInProgress") && cmd.Contains("windeploy"));
            }
            finally { Rodar(OpsReal.Sys("subst.exe"), livre + ": /d"); }
        }

        Secao("Scripts embutidos no arquivo de resposta (sem depender de $OEM$)");
        T("comando de extração cabe no limite de 259 caracteres", GeradorResposta.ComandoExtrair.Length <= 259, GeradorResposta.ComandoExtrair.Length + " caracteres");
        T("extração é o 1º comando da fase specialize", doc.SelectSingleNode("//u:settings[@pass='specialize']//u:RunSynchronousCommand[u:Order='1']/u:Path", ns).InnerText == GeradorResposta.ComandoExtrair);
        T("especializar.ps1 roda da pasta fixa", doc.SelectSingleNode("//u:settings[@pass='specialize']", ns).InnerText.Contains(GeradorResposta.PastaScripts + "\\especializar.ps1"));
        T("nada procura $OEM$ ou letra de unidade", !xml.Contains("for %d in") && !xml.Contains("if exist"));
        foreach (var caso in new[] { new { Nome = "com tudo", Xml = xml, P = p2 }, new { Nome = "mínimo", Xml = xml3, P = p3 } })
        {
            string dirExt = Path.Combine(pasta, "extrair-" + (caso.P == p2 ? "a" : "b"));
            if (Directory.Exists(dirExt)) Directory.Delete(dirExt, true);
            Directory.CreateDirectory(dirExt);
            string xmlTeste = Path.Combine(dirExt, "unattend.xml");
            File.WriteAllText(xmlTeste, caso.Xml.Replace(GeradorResposta.PastaScripts, Path.Combine(dirExt, "Scripts")), new UTF8Encoding(false));
            string cmd = GeradorResposta.ComandoExtrair.Replace(@"C:\Windows\Panther\unattend.xml", xmlTeste);
            string saidaExt = Rodar("powershell.exe", cmd.Substring("powershell.exe ".Length));
            var esperados = new Dictionary<string, string> { { "especializar.ps1", GeradorResposta.ScriptEspecializar(caso.P) }, { "primeiro-logon.ps1", GeradorResposta.ScriptPrimeiroLogon(caso.P) } };
            if (caso.P.Programas.Count > 0) esperados["instalar-programas.ps1"] = GeradorResposta.ScriptInstalarProgramas(caso.P);
            foreach (var kv in esperados)
            {
                string f = Path.Combine(dirExt, "Scripts", kv.Key);
                string lido = File.Exists(f) ? File.ReadAllText(f, Encoding.UTF8).Trim() : null;
                string esperado = kv.Value.Replace(GeradorResposta.PastaScripts, Path.Combine(dirExt, "Scripts")).Trim();
                T("extrai " + kv.Key + " idêntico (" + caso.Nome + ")", lido != null && lido.Replace("\r\n", "\n") == esperado.Replace("\r\n", "\n"), lido == null ? "não extraiu: " + saidaExt.Trim() : "");
                if (lido != null)
                {
                    string sx = Rodar("powershell.exe", "-NoProfile -Command \"$e=$null; [void][System.Management.Automation.Language.Parser]::ParseFile('" + f + "',[ref]$null,[ref]$e); if ($e) { $e | ForEach-Object { $_.Message + ' linha ' + $_.Extent.StartLineNumber } } else { 'SEM-ERROS' }\"");
                    T(kv.Key + " extraído sem erro de sintaxe (" + caso.Nome + ")", sx.Trim() == "SEM-ERROS", sx.Trim());
                }
            }
        }

        Secao("Presets (Básico, Gamer, Extremo, Não sei configurar)");
        T("4 presets", Presets.Todos.Count == 4 && Presets.Todos.Select(x => x.Nome).SequenceEqual(new[] { "Básico", "Gamer", "Extremo", "Não sei configurar" }));
        T("presets são todos diferentes entre si", Presets.Todos.All(a => Presets.Todos.Count(b => b.Combina(PersDe(a))) == 1));
        T("Extremo marca TODAS as otimizações", Presets.Todos.First(x => x.Id == "extremo").Otimizacoes.Count == Catalogo.Otimizacoes.Count);
        T("Não sei configurar instala os programas sozinho", Presets.Todos.First(x => x.Id == "naosei").InstalarSozinho);
        T("configuração padrão de quem abre a ferramenta não bate com preset errado", Presets.Detectar(new Personalizacao()) == null || Presets.Detectar(new Personalizacao()).Id != "extremo");
        foreach (var pr in Presets.Todos)
        {
            var pp = new Personalizacao { Usuario = "Seu Nome", NomePc = "PC-TESTE", Edicao = "Pro" };
            pr.Aplicar(pp);
            string n = pr.Nome;
            T(n + ": todas as otimizações existem no catálogo", pr.Otimizacoes.All(id => Catalogo.Otimizacoes.Any(o => o.Id == id)), string.Join(",", pr.Otimizacoes.Where(id => !Catalogo.Otimizacoes.Any(o => o.Id == id))));
            T(n + ": todos os programas existem no catálogo", pr.Programas.All(id => Catalogo.Programas.Any(o => o.Id == id)), string.Join(",", pr.Programas.Where(id => !Catalogo.Programas.Any(o => o.Id == id))));
            T(n + ": tem programas para o atalho", pr.Programas.Count > 0);
            T(n + ": mantém conta, nome do PC e edição", pp.Usuario == "Seu Nome" && pp.NomePc == "PC-TESTE" && pp.Edicao == "Pro" && pp.Validar() == null);
            T(n + ": é reconhecido depois de aplicado", Presets.Detectar(pp) == pr);
            string xp = GeradorResposta.Xml(pp, iso);
            T(n + ": arquivo de resposta válido", Valido(xp));
            string dirP = Path.Combine(pasta, "preset-" + pr.Id);
            if (Directory.Exists(dirP)) Directory.Delete(dirP, true);
            Directory.CreateDirectory(dirP);
            string xmlP = Path.Combine(dirP, "unattend.xml");
            File.WriteAllText(xmlP, xp.Replace(GeradorResposta.PastaScripts, Path.Combine(dirP, "Scripts")), new UTF8Encoding(false));
            Rodar("powershell.exe", GeradorResposta.ComandoExtrair.Replace(@"C:\Windows\Panther\unattend.xml", xmlP).Substring("powershell.exe ".Length));
            var erros = new List<string>();
            foreach (var arq in new[] { "especializar.ps1", "primeiro-logon.ps1", "instalar-programas.ps1" })
            {
                string f = Path.Combine(dirP, "Scripts", arq);
                if (!File.Exists(f)) { erros.Add(arq + " não extraído"); continue; }
                string sx = Rodar("powershell.exe", "-NoProfile -Command \"$e=$null; [void][System.Management.Automation.Language.Parser]::ParseFile('" + f + "',[ref]$null,[ref]$e); if ($e) { $e | ForEach-Object { $_.Message + ' linha ' + $_.Extent.StartLineNumber } } else { 'SEM-ERROS' }\"");
                if (sx.Trim() != "SEM-ERROS") erros.Add(arq + ": " + sx.Trim());
            }
            T(n + ": 3 scripts extraídos e sem erro de sintaxe", erros.Count == 0, string.Join(" | ", erros));
            string inst = File.Exists(Path.Combine(dirP, "Scripts", "instalar-programas.ps1")) ? File.ReadAllText(Path.Combine(dirP, "Scripts", "instalar-programas.ps1")) : "";
            T(n + ": instalador tem exatamente os programas do preset", pr.Programas.All(id => inst.Contains("'" + id + "'")) && Catalogo.Programas.Where(c => !pr.Programas.Contains(c.Id)).All(c => !inst.Contains("'" + c.Id + "'")));
            string pl = GeradorResposta.ScriptPrimeiroLogon(pp), es = GeradorResposta.ScriptEspecializar(pp);
            T(n + ": atalho \"Instalar Programas (Xerife)\" na área de trabalho", pl.Contains("Instalar Programas (Xerife).lnk"));
            T(n + ": instala sozinho só quando o preset pede", pl.Contains("Start-Process") == pr.InstalarSozinho);
            var marcadas = Catalogo.Otimizacoes.Where(o => pr.Otimizacoes.Contains(o.Id));
            var fora = Catalogo.Otimizacoes.Where(o => !pr.Otimizacoes.Contains(o.Id));
            Func<Item, string> trecho = o => (o.Maquina.Length > 0 ? o.Maquina : o.Usuario.Length > 0 ? o.Usuario : o.PrimeiroLogon).Split('\n')[0].Trim();
            T(n + ": ajustes marcados entram nos scripts", marcadas.All(o => (es + pl).Contains(trecho(o))), string.Join(",", marcadas.Where(o => !(es + pl).Contains(trecho(o))).Select(o => o.Id)));
            T(n + ": ajustes desmarcados ficam de fora", fora.All(o => !(es + pl).Contains(trecho(o))), string.Join(",", fora.Where(o => (es + pl).Contains(trecho(o))).Select(o => o.Id)));
        }

        Secao("Scripts de pós-instalação (sintaxe PowerShell)");
        string dirScripts = Path.Combine(pasta, "scripts");
        Directory.CreateDirectory(dirScripts);
        var scripts = new Dictionary<string, string>
        {
            { "especializar.ps1", GeradorResposta.ScriptEspecializar(p2) },
            { "primeiro-logon.ps1", GeradorResposta.ScriptPrimeiroLogon(p2) },
            { "instalar-programas.ps1", GeradorResposta.ScriptInstalarProgramas(p2) },
        };
        foreach (var kv in scripts)
        {
            string f = Path.Combine(dirScripts, kv.Key);
            File.WriteAllText(f, kv.Value, new UTF8Encoding(true));
            string saida = Rodar("powershell.exe", "-NoProfile -Command \"$e=$null; [void][System.Management.Automation.Language.Parser]::ParseFile('" + f + "',[ref]$null,[ref]$e); if ($e) { $e | ForEach-Object { $_.Message + ' linha ' + $_.Extent.StartLineNumber } } else { 'SEM-ERROS' }\"");
            T(kv.Key + " sem erro de sintaxe", saida.Trim() == "SEM-ERROS", saida.Trim());
        }
        T("todos os " + Catalogo.Programas.Count + " programas no instalador", Catalogo.Programas.All(pg => scripts["instalar-programas.ps1"].Contains("'" + pg.Id + "'")));
        T("WhatsApp vem da Microsoft Store", scripts["instalar-programas.ps1"].Contains("Id = '9NKSQGP7F2NH'; Nome = 'WhatsApp'; Fonte = 'msstore'"));
        T("atalho na área de trabalho", scripts["primeiro-logon.ps1"].Contains("Instalar Programas (Xerife).lnk"));
        T("instala sozinho quando pedido", scripts["primeiro-logon.ps1"].Contains("Start-Process"));
        T("senha é apagada do script depois", scripts["primeiro-logon.ps1"].Contains("apaga a senha"));
        T("conta vira administrador (por SID, funciona em qualquer idioma)", scripts["especializar.ps1"].Contains("S-1-5-32-544"));
        T("ajustes vão para o perfil padrão", scripts["especializar.ps1"].Contains("Users\\Default\\NTUSER.DAT"));
        T("aspas na senha não quebram o script", scripts["especializar.ps1"].Contains("$s = 's3nh@<&>\"'''"));

        // execução real dos ajustes num registro de teste (HKCU\Software\XerifeTesteTemp)
        string fR = Path.Combine(dirScripts, "teste-registro.ps1");
        string funcR = GeradorResposta.FuncaoR;
        T("função de registro não usa nome reservado do PowerShell", !Rodar("powershell.exe", "-NoProfile -Command \"(Get-Alias RegX -ErrorAction SilentlyContinue) -eq $null\"").Contains("False"));
        var corpoUsr = string.Join("\n", Catalogo.Otimizacoes.Where(o => o.Usuario.Length > 0).Select(o => o.Usuario));
        File.WriteAllText(fR, funcR + "\n$H = 'HKCU:\\Software\\XerifeTesteTemp'\n" + corpoUsr + "\n(Get-ChildItem -Recurse $H | Measure-Object).Count\nRemove-Item -Recurse -Force $H\n", new UTF8Encoding(true));
        string sr = Rodar("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + fR + "\"");
        T("ajustes de usuário gravam no registro de verdade (área de teste)", !sr.Contains("falhou") && sr.Trim().Length > 0 && int.Parse(sr.Trim().Split('\n').Last()) >= 8, sr.Trim().Replace("\r\n", " | "));

        Secao("Chave de apoio e JSON");
        T("normaliza chave com espaços e minúsculas", Apoio.Normalizar(" xrf-abcd efgh-2345-6789 ") == "XRF-ABCD-EFGH-2345-6789");
        T("normaliza chave sem o XRF", Apoio.Normalizar("ABCDEFGH23456789") == "XRF-ABCD-EFGH-2345-6789");
        T("recusa chave curta", Apoio.Normalizar("XRF-1234") == null);
        var j = JsonMini.Ler("{\"ok\":true,\"pago\":false,\"valor\":10.5,\"chave\":\"XRF-AAAA\",\"qr\":\"a\\/b\\u00e7\",\"lista\":[1,2,{\"x\":null}]}") as Dictionary<string, object>;
        T("lê JSON do site", j != null && (bool)j["ok"] && !(bool)j["pago"] && (double)j["valor"] == 10.5 && (string)j["qr"] == "a/bç");
        string js = JsonMini.Serializar(new Dictionary<string, object> { { "nome", "PC \"X\"\\" }, { "n", 3 } });
        T("escreve JSON", js == "{\"nome\":\"PC \\\"X\\\"\\\\\",\"n\":3}", js);
        T("id do aparelho é hash (sem dados pessoais)", System.Text.RegularExpressions.Regex.IsMatch(Apoio.IdAparelho(), "^[0-9a-f]{48}$"));

        Secao("Validação da conta");
        T("nome vazio recusado", new Personalizacao { Usuario = "" }.Validar() != null);
        T("nome reservado recusado", new Personalizacao { Usuario = "Administrador" }.Validar() != null);
        T("nome com símbolo recusado", new Personalizacao { Usuario = "a/b" }.Validar() != null);
        T("nome do PC com acento recusado", new Personalizacao { Usuario = "Ana", NomePc = "PCdaAná" }.Validar() != null);
        T("nome normal aceito", new Personalizacao { Usuario = "João", NomePc = "PC-SALA" }.Validar() == null);
    }

    static Personalizacao PersDe(Preset pr) { var p = new Personalizacao(); pr.Aplicar(p); return p; }

    static bool Valido(string x) { try { new XmlDocument().LoadXml(x); return true; } catch { return false; } }

    static string Rodar(string exe, string a)
    {
        var p = Process.Start(new ProcessStartInfo(exe, a) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 });
        p.StandardInput.Close();
        string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return o;
    }

    static string Ps(string script)
    {
        string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8\n" + script));
        return Rodar("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + b64);
    }

    // ==================================================================================== VHD (real)
    static void TestesVhd()
    {
        string vhdx = Path.Combine(pasta, "disco-teste.vhdx");
        string loja = Path.Combine(pasta, "bcd-copia");
        string sistema = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Secao("Preparando o laboratório (disco virtual de 24 GB + cópia do boot)");
        Ps("Get-WindowsImage -Mounted | Where-Object { $_.Path -like '" + pasta + "*' } | ForEach-Object { Dismount-WindowsImage -Path $_.Path -Discard | Out-Null }");
        string bcdAntes = Rodar(OpsReal.Sys("bcdedit.exe"), "/enum all");
        T("boot do sistema lido (só leitura)", bcdAntes.Contains("{bootmgr}"));
        if (File.Exists(loja)) File.Delete(loja);
        Rodar(OpsReal.Sys("bcdedit.exe"), "/export \"" + loja + "\"");
        T("cópia do boot criada para o teste", File.Exists(loja));

        if (File.Exists(vhdx)) { Ps("Dismount-DiskImage -ImagePath '" + vhdx + "' -ErrorAction SilentlyContinue | Out-Null"); File.Delete(vhdx); }
        string dp = Path.Combine(pasta, "dp.txt");
        File.WriteAllText(dp, "create vdisk file=\"" + vhdx + "\" maximum=24576 type=expandable\nselect vdisk file=\"" + vhdx + "\"\nattach vdisk\nconvert gpt\ncreate partition primary\nformat quick fs=ntfs label=TESTE-C\nassign\n", Encoding.ASCII);
        Rodar(OpsReal.Sys("diskpart.exe"), "/s \"" + dp + "\"");
        Thread.Sleep(2500);
        var d = DriveInfo.GetDrives().FirstOrDefault(x => { try { return x.IsReady && x.VolumeLabel == "TESTE-C"; } catch { return false; } });
        T("disco virtual montado com a unidade TESTE-C", d != null);
        if (d == null) return;
        char letra = d.Name[0];
        T("a unidade de teste NÃO é a do sistema", d.Name != sistema, d.Name + " vs " + sistema);
        if (d.Name == sistema) return;
        // um pouco de "arquivos do usuário" na unidade de teste
        Directory.CreateDirectory(letra + @":\Meus Arquivos");
        Escrever(letra + @":\Meus Arquivos\foto.jpg", 5 * 1024 * 1024, 9);
        string hashFoto = Hash(letra + @":\Meus Arquivos\foto.jpg");

        // ISO de verdade (com boot.wim de verdade: 2 imagens, como a da Microsoft)
        string raizIso = IsoPasta("iso-real");
        File.Delete(Path.Combine(raizIso, "sources\\boot.wim"));
        string capA = Path.Combine(pasta, "capA"), capB = Path.Combine(pasta, "capB");
        foreach (var x in new[] { capA, capB }) { if (Directory.Exists(x)) Directory.Delete(x, true); Directory.CreateDirectory(Path.Combine(x, "Windows\\System32")); File.WriteAllText(Path.Combine(x, "Windows\\System32\\teste.txt"), x); }
        string wim = Path.Combine(raizIso, "sources\\boot.wim");
        string sw = Ps("New-WindowsImage -ImagePath '" + wim + "' -CapturePath '" + capA + "' -Name 'Microsoft Windows PE (amd64)' | Out-Null; Add-WindowsImage -ImagePath '" + wim + "' -CapturePath '" + capB + "' -Name 'Microsoft Windows Setup (amd64)' | Out-Null; (Get-WindowsImage -ImagePath '" + wim + "').Count");
        T("boot.wim de teste com 2 imagens", sw.Trim().EndsWith("2"), sw.Trim());
        string isoArq = Path.Combine(pasta, "Windows-teste.iso");
        CriarIso(raizIso, isoArq);
        T("ISO de teste criada", File.Exists(isoArq) && new FileInfo(isoArq).Length > 40L * 1024 * 1024, Util.Tam(new FileInfo(isoArq).Length));

        var ops = new OpsReal();
        var log = new StringBuilder();
        ops.Rastro = s => log.AppendLine(s);
        var m = new Motor(ops);
        m.Log += (s, n) => { log.AppendLine("[" + n + "] " + s); Console.WriteLine("     " + s); };
        var antes = ops.Volume(letra);
        T("leu a unidade de teste", antes.Tamanho > 20 * Util.GB, Util.Tam(antes.Tamanho));
        var pers = new Personalizacao { Usuario = "Teste" };
        var opc = new Opcoes { Iso = isoArq, Unidade = letra, TamanhoGB = 10, LojaBcd = loja, PastaEstado = Path.Combine(pasta, "estado"), Personalizacao = pers, CaminhoFerramenta = Process.GetCurrentProcess().MainModule.FileName };

        Secao("Erro proposital na última etapa: tem que desfazer tudo de verdade");
        opc.FalharEm = "boot";
        bool erro = false;
        try { m.Criar(opc, CancellationToken.None); } catch (ErroAmigavel) { erro = true; }
        var aposErro = ops.Volume(letra);
        T("deu o erro simulado", erro);
        T("unidade voltou ao tamanho original", aposErro.Tamanho == antes.Tamanho, Util.Tam(aposErro.Tamanho));
        T("partição do pendrive foi apagada", !DriveInfo.GetDrives().Any(x => { try { return x.IsReady && x.VolumeLabel == Motor.Rotulo; } catch { return false; } }));
        T("nenhuma entrada sobrou no boot", !Rodar(OpsReal.Sys("bcdedit.exe"), "/store \"" + loja + "\" /enum all").Contains(Motor.MarcaDispositivo));
        T("ISO foi desmontada", !Ps("(Get-DiskImage -ImagePath '" + isoArq + "').Attached").Contains("True"));

        Secao("Criação de verdade no disco virtual");
        opc.FalharEm = null;
        var cron = Stopwatch.StartNew();
        Ex("criar o pendrive virtual", () => m.Criar(opc, CancellationToken.None));
        T("levou " + cron.Elapsed.TotalSeconds.ToString("0") + " s", true);
        var depois = ops.Volume(letra);
        T("unidade diminuiu 10 GB", antes.Tamanho - depois.Tamanho == 10 * Util.GB, Util.Tam(antes.Tamanho) + " -> " + Util.Tam(depois.Tamanho));
        var pvd = DriveInfo.GetDrives().FirstOrDefault(x => { try { return x.IsReady && x.VolumeLabel == Motor.Rotulo; } catch { return false; } });
        T("partição " + Motor.Rotulo + " criada", pvd != null);
        if (pvd == null) return;
        var pvVol = ops.Volume(pvd.Name[0]);
        T("pendrive com 10 GB", Math.Abs(pvVol.Tamanho - 10 * Util.GB) < Util.MB, Util.Tam(pvVol.Tamanho));
        T("pendrive colado logo depois da unidade", pvVol.Offset == depois.Offset + depois.Tamanho);
        T("pendrive é NTFS", pvVol.SistemaArquivos == "NTFS");
        string r = pvd.Name;
        var orig = Directory.GetFiles(raizIso, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith("boot.wim")).ToList();
        int iguais = orig.Count(f => { string c = r + f.Substring(raizIso.Length + 1); return File.Exists(c) && Hash(c) == Hash(f); });
        T("todos os arquivos da ISO copiados idênticos", iguais == orig.Count, iguais + "/" + orig.Count);
        T("autounattend.xml na raiz e em sources", File.Exists(r + "autounattend.xml") && File.Exists(r + "sources\\autounattend.xml"));
        T("scripts de pós-instalação ($OEM$)", File.Exists(r + "sources\\$OEM$\\$$\\Setup\\Scripts\\Xerife\\especializar.ps1") && File.Exists(r + "sources\\$OEM$\\$$\\Setup\\Scripts\\Xerife\\primeiro-logon.ps1"));
        T("cópia da ferramenta no pendrive", File.Exists(r + "XerifePenVirtual\\XerifePenVirtual.exe"));
        T("estado salvo no pendrive", File.Exists(r + "XerifePenVirtual\\estado.ini"));
        T("leia-me, INSTALAR.cmd e INSTALAR DE NOVO.cmd", File.Exists(r + "LEIA-ME - PENDRIVE VIRTUAL.txt") && File.Exists(r + "INSTALAR.cmd") && File.Exists(r + "INSTALAR DE NOVO.cmd") && File.ReadAllText(r + "INSTALAR DE NOVO.cmd").Contains("/displayorder " + m.GuidSistema));
        // boot.wim (imagem 2): tem o script de partida e NÃO tem o arquivo de resposta (ele fica só na raiz)
        string mnt = Path.Combine(pasta, "mnt-conferir");
        mnt += DateTime.Now.ToString("HHmmss");
        Directory.CreateDirectory(mnt);
        string dentro = Ps("Mount-WindowsImage -ImagePath '" + r + "sources\\boot.wim' -Index 2 -Path '" + mnt + "' -ReadOnly | Out-Null; 'XML=' + (Test-Path '" + mnt + "\\autounattend.xml'); 'INI=' + (Test-Path '" + mnt + "\\Windows\\System32\\winpeshl.ini'); 'CMD=' + (Test-Path '" + mnt + "\\Windows\\System32\\xpv-partida.cmd'); [GC]::Collect(); Start-Sleep 2; for ($i=0; $i -lt 5; $i++) { try { Dismount-WindowsImage -Path '" + mnt + "' -Discard -ErrorAction Stop | Out-Null; break } catch { Start-Sleep 3 } }");
        T("boot.wim tem winpeshl.ini e o script de partida", dentro.Contains("INI=True") && dentro.Contains("CMD=True"), dentro.Trim());
        T("arquivo de resposta NÃO fica dentro do boot.wim", dentro.Contains("XML=False"), dentro.Trim());
        T("arquivo de resposta na raiz do pendrive", File.Exists(r + "autounattend.xml"));
        string bcdCopia = Rodar(OpsReal.Sys("bcdedit.exe"), "/store \"" + loja + "\" /enum all /v");
        T("entrada \"" + Motor.NomeBoot + "\" no boot (cópia)", bcdCopia.Contains(Motor.NomeBoot) || bcdCopia.Contains("Instala"));
        T("entrada aponta para o boot.wim do pendrive", bcdCopia.ToLowerInvariant().Contains("\\sources\\boot.wim"));
        T("dispositivo ramdisk com boot.sdi", bcdCopia.Contains("\\boot\\boot.sdi"));
        T("no menu de boot (bootmgr)", Util.BlocosBcd(Rodar(OpsReal.Sys("bcdedit.exe"), "/store \"" + loja + "\" /enum {bootmgr} /v")).Any(b => b.ToLowerInvariant().Contains(m.GuidSistema) && !b.ToLowerInvariant().Contains("bootsequence")));
        T("arquivos do usuário intactos", Hash(letra + @":\Meus Arquivos\foto.jpg") == hashFoto);
        T("ISO desmontada no fim", !Ps("(Get-DiskImage -ImagePath '" + isoArq + "').Attached").Contains("True"));

        Secao("Remover e devolver o espaço (de verdade)");
        var pv = m.Existente(pvd.Name[0]);
        T("ferramenta encontra o pendrive virtual", pv != null && pv.Estado.ContainsKey("guidOs"));
        Ex("remover", () => m.Remover(pv, loja));
        var fim = ops.Volume(letra);
        T("unidade voltou ao tamanho original (ou maior, juntando sobras do fim do disco)", fim.Tamanho >= antes.Tamanho && fim.Tamanho - antes.Tamanho <= 2 * Util.MB, antes.Tamanho + " -> " + fim.Tamanho + " bytes");
        T("partição do pendrive sumiu", !DriveInfo.GetDrives().Any(x => { try { return x.IsReady && x.VolumeLabel == Motor.Rotulo; } catch { return false; } }));
        T("boot limpo (cópia)", !Rodar(OpsReal.Sys("bcdedit.exe"), "/store \"" + loja + "\" /enum all").Contains(Motor.MarcaDispositivo));
        T("arquivos do usuário intactos no fim", Hash(letra + @":\Meus Arquivos\foto.jpg") == hashFoto);

        Secao("O boot de verdade do PC não foi tocado");
        string bcdDepois = Rodar(OpsReal.Sys("bcdedit.exe"), "/enum all");
        T("boot do sistema idêntico ao do começo", bcdDepois == bcdAntes);

        // limpeza
        File.WriteAllText(dp, "select vdisk file=\"" + vhdx + "\"\ndetach vdisk\n", Encoding.ASCII);
        Rodar(OpsReal.Sys("diskpart.exe"), "/s \"" + dp + "\"");
        try { File.Delete(vhdx); File.Delete(isoArq); } catch { }
        T("laboratório desmontado e apagado", !File.Exists(vhdx));
        File.WriteAllText(Path.Combine(pasta, "log-vhd.txt"), log.ToString(), new UTF8Encoding(true));
    }

    static string Hash(string f) { using (var s = SHA256.Create()) using (var x = File.OpenRead(f)) return BitConverter.ToString(s.ComputeHash(x)); }

    static void CriarIso(string origem, string destino)
    {
        dynamic fsi = Activator.CreateInstance(Type.GetTypeFromProgID("IMAPI2FS.MsftFileSystemImage"));
        fsi.FileSystemsToCreate = 7;   // ISO9660 + Joliet + UDF
        fsi.VolumeName = "TESTE_WIN";
        fsi.FreeMediaBlocks = 0;
        fsi.Root.AddTree(origem, false);
        dynamic res = fsi.CreateResultImage();
        var st = (IStream)res.ImageStream;
        var buf = new byte[1 << 20];
        IntPtr lido = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
        try
        {
            using (var f = File.Create(destino))
            {
                while (true)
                {
                    st.Read(buf, buf.Length, lido);
                    int n = System.Runtime.InteropServices.Marshal.ReadInt32(lido);
                    if (n <= 0) break;
                    f.Write(buf, 0, n);
                }
            }
        }
        finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(lido); }
    }
}
