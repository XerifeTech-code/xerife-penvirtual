using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace PenVirtual
{
    public enum Nivel { Info, Ok, Aviso, Erro, Passo }

    /// <summary>Erro com mensagem já pronta para mostrar ao usuário.</summary>
    public class ErroAmigavel : Exception
    {
        public ErroAmigavel(string msg) : base(msg) { }
    }

    public class Opcoes
    {
        public string Iso;                 // arquivo .iso (ou pasta já extraída, usada nos testes)
        public char Unidade = 'C';         // unidade que vai ceder o espaço
        public int TamanhoGB = 10;         // tamanho do pendrive virtual
        public string LojaBcd;             // null = boot do sistema; arquivo = cópia (testes)
        public string CaminhoFerramenta;   // exe que vai de backup para o pendrive virtual
        public string PastaEstado;         // onde guardar o estado no PC (padrão ProgramData)
        public string FalharEm;            // testes: força falha numa etapa para testar o "desfazer"
        public Personalizacao Personalizacao; // null ou desligada = instalação padrão
    }

    public class InfoParticao
    {
        public int Numero;
        public long Offset, Tamanho;
        public char Letra;                 // '\0' = sem letra
        public string Tipo;
        public long Fim { get { return Offset + Tamanho; } }
    }

    public class InfoVolume
    {
        public char Letra;
        public int Disco, Particao;
        public long Offset, Tamanho, TamanhoMin, TamanhoMax, Livre, TamanhoDisco;
        public string Estilo = "GPT", SistemaArquivos = "NTFS", Rotulo = "", NomeDisco = "", Barramento = "";
        public bool BitLocker, EhSistema;
        public int QtdParticoes;
    }

    public class InfoIso
    {
        public string Raiz;
        public long Bytes;
        public int Arquivos;
        public string Nome = "Windows";
        public string Versao = "";
        public int Build;
        public string Arquitetura = "x64";
        public string ArquivoInstalacao = "";
        public string Idioma = "";
        public List<string> Problemas = new List<string>();
        public bool Valida { get { return Problemas.Count == 0; } }
    }

    public class InfoPenVirtual
    {
        public char Letra;
        public string Raiz;
        public Dictionary<string, string> Estado = new Dictionary<string, string>();
        public long Tamanho;
        public string Descricao;
    }

    /// <summary>Tudo que mexe no sistema passa por aqui. Há uma versão real e uma simulada.</summary>
    public interface IOps
    {
        bool Uefi { get; }
        bool Simulado { get; }
        InfoVolume Volume(char letra);
        List<InfoParticao> Particoes(int disco);
        string MontarIso(string iso, out bool montouAgora);
        void DesmontarIso(string iso);
        List<string> LimparAtualizacaoPendente();   // tira $WINDOWS.~BT / $Windows.~WS (resto de atualização do Windows Update)
        void Encolher(int disco, int particao, long novoTamanho);
        char CriarParticao(int disco, long offset, long tamanho, string rotulo, bool mbr, out int numero);
        void RemoverParticao(int disco, int particao, char letra);
        void Redimensionar(int disco, long offset, long tamanho); // tamanho <= 0 = máximo
        string Bcd(string loja, params string[] args);
        void ExportarBcd(string loja, string destino);
        void SuspenderBitLocker(char letra);
        int InjetarNoBootWim(string bootWim, string pastaArquivos);   // copia a pasta para dentro da imagem do instalador; devolve o índice
        void CopiarArquivo(string de, string para, Action<long> progresso, CancellationToken ct);
        void Esperar(int ms);
    }

    public static class Util
    {
        public const long MB = 1024L * 1024;
        public const long GB = 1024L * MB;

        public static string Tam(long b)
        {
            if (b >= GB) return (b / (double)GB).ToString("0.0") + " GB";
            if (b >= MB) return (b / (double)MB).ToString("0") + " MB";
            return (b / 1024.0).ToString("0") + " KB";
        }

        public static string AchaGuid(string texto)
        {
            var m = Regex.Match(texto ?? "", @"\{[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}");
            return m.Success ? m.Value.ToLowerInvariant() : null;
        }

        /// <summary>Lê o timeout do bloco {bootmgr} sem depender do idioma do Windows.</summary>
        public static int? LerTimeout(string enumBootmgr)
        {
            foreach (var linha in (enumBootmgr ?? "").Split('\n'))
            {
                var m = Regex.Match(linha.TrimEnd('\r'), @"^(timeout|tempo limite|délai d'attente|tiempo de espera)\s+(\d+)\s*$", RegexOptions.IgnoreCase);
                if (m.Success) return int.Parse(m.Groups[2].Value);
            }
            foreach (var linha in (enumBootmgr ?? "").Split('\n'))
            {
                var m = Regex.Match(linha.TrimEnd('\r'), @"^[^\s{}=\\]+(?: [^\s{}=\\]+)?\s{2,}(\d+)\s*$");
                if (m.Success) return int.Parse(m.Groups[1].Value);
            }
            return null;
        }

        /// <summary>Separa a saída de "bcdedit /enum all" em blocos (uma entrada por bloco).</summary>
        public static List<string> BlocosBcd(string saida)
        {
            var blocos = new List<string>();
            var atual = new StringBuilder();
            foreach (var l in (saida ?? "").Replace("\r", "").Split('\n'))
            {
                if (l.Trim().Length == 0)
                {
                    if (atual.Length > 0) { blocos.Add(atual.ToString()); atual.Clear(); }
                }
                else atual.AppendLine(l);
            }
            if (atual.Length > 0) blocos.Add(atual.ToString());
            return blocos;
        }

        public static Dictionary<string, string> LerIni(string caminho)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(caminho)) return d;
            foreach (var l in File.ReadAllLines(caminho, Encoding.UTF8))
            {
                int i = l.IndexOf('=');
                if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            return d;
        }

        public static void GravarIni(string caminho, Dictionary<string, string> d)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(caminho));
            File.WriteAllLines(caminho, d.Select(kv => kv.Key + "=" + kv.Value), new UTF8Encoding(false));
        }

        /// <summary>Idioma da ISO. 1º o sources\lang.ini ([Available UI Languages]); depois a pasta com setup.exe.mui.
        /// Não basta "a primeira pasta xx-yy": ISOs pt-BR trazem também ca-es, eu-es, gl-es (pacotes parciais).</summary>
        public static string IdiomaDaIso(string raiz)
        {
            string fonte = Path.Combine(raiz, "sources");
            Func<string, string> cultura = n => { try { return new System.Globalization.CultureInfo(n.Trim()).Name; } catch { return null; } };
            try
            {
                string ini = Path.Combine(fonte, "lang.ini");
                if (File.Exists(ini))
                {
                    bool secao = false;
                    foreach (var l in File.ReadAllLines(ini))
                    {
                        string t = l.Trim();
                        if (t.StartsWith("[")) { secao = t.Equals("[Available UI Languages]", StringComparison.OrdinalIgnoreCase); continue; }
                        if (secao && t.Contains("="))
                        {
                            var c = cultura(t.Substring(0, t.IndexOf('=')));
                            if (c != null) return c;
                        }
                    }
                }
            }
            catch { }
            try
            {
                var pastas = Directory.GetDirectories(fonte).Where(d => Regex.IsMatch(Path.GetFileName(d), "^[a-z]{2,3}-[a-z]{2,4}$", RegexOptions.IgnoreCase)).ToList();
                foreach (var d in pastas)
                    if (File.Exists(Path.Combine(d, "setup.exe.mui")) || File.Exists(Path.Combine(d, "setup.rll")))
                    { var c = cultura(Path.GetFileName(d)); if (c != null) return c; }
                if (pastas.Count == 1) return cultura(Path.GetFileName(pastas[0])) ?? "";
            }
            catch { }
            return "";
        }

        public static string NomeWindows(int build, out string versao)
        {
            versao = "";
            if (build >= 26200) versao = "25H2";
            else if (build >= 26100) versao = "24H2";
            else if (build >= 22631) versao = "23H2";
            else if (build >= 22621) versao = "22H2";
            else if (build >= 22000) versao = "21H2";
            else if (build >= 19045) versao = "22H2";
            else if (build >= 19044) versao = "21H2";
            else if (build >= 19041) versao = "2004";
            if (build >= 22000) return "Windows 11";
            if (build >= 10240) return "Windows 10";
            if (build >= 9600) return "Windows 8.1";
            if (build >= 7600) return "Windows 7";
            return "Windows";
        }
    }

    public class Motor
    {
        public const string Rotulo = "PENVIRTUAL-NAO-APAGAR";
        public const string NomeBoot = "Instalação do Windows";
        public const string MarcaDispositivo = "Xerife PenVirtual RAM";
        public const string PastaFerramenta = "XerifePenVirtual";
        public const string ArquivoEstado = "estado.ini";

        public static readonly string[] NomesEtapas =
        {
            "Verificar ISO e unidade",
            "Guardar cópia do boot atual",
            "Diminuir a unidade",
            "Criar o pendrive virtual",
            "Copiar os arquivos da ISO",
            "Preparar a instalação personalizada",
            "Salvar a ferramenta no pendrive",
            "Criar a entrada de boot",
        };

        public static readonly string[] NomesEtapasRemover =
        {
            "Localizar o pendrive virtual",
            "Apagar a entrada de boot",
            "Excluir a partição",
            "Devolver o espaço para a unidade",
        };

        readonly IOps ops;
        public event Action<string, Nivel> Log;
        public event Action<int, Nivel> Etapa;          // índice, estado (Passo = rodando, Ok, Erro, Aviso = pulado)
        public event Action<double, string> Progresso;  // 0..1

        public string GuidSistema, GuidDispositivo, LetraCriada;
        public InfoIso UltimaIso;
        public Dictionary<string, string> UltimoEstado;

        public Motor(IOps ops) { this.ops = ops; }

        void L(string t, Nivel n = Nivel.Info) { var h = Log; if (h != null) h(t, n); }
        void E(int i, Nivel n) { var h = Etapa; if (h != null) h(i, n); }
        void P(double v, string t) { var h = Progresso; if (h != null) h(Math.Max(0, Math.Min(1, v)), t); }

        // ------------------------------------------------------------------ ISO
        public InfoIso AnalisarIso(string iso, bool manterMontada = false)
        {
            var info = new InfoIso();
            if (string.IsNullOrEmpty(iso) || (!File.Exists(iso) && !Directory.Exists(iso)))
            {
                info.Problemas.Add("Arquivo ISO não encontrado.");
                return info;
            }
            bool pasta = Directory.Exists(iso);
            bool montou = false;
            try
            {
                info.Raiz = pasta ? iso : ops.MontarIso(iso, out montou);
                ExaminarRaiz(info);
            }
            catch (ErroAmigavel ex) { info.Problemas.Add(ex.Message); }
            catch (Exception ex) { info.Problemas.Add("Não consegui abrir a ISO: " + ex.Message); }
            finally
            {
                if (!pasta && montou && !manterMontada)
                {
                    try { ops.DesmontarIso(iso); } catch { }
                }
            }
            return info;
        }

        static void ExaminarRaiz(InfoIso info)
        {
            string r = info.Raiz;
            Func<string, bool> tem = rel => File.Exists(Path.Combine(r, rel));
            if (!tem(@"sources\boot.wim")) info.Problemas.Add("A ISO não tem sources\\boot.wim. Não parece ser uma ISO de instalação do Windows.");
            if (!tem(@"boot\boot.sdi")) info.Problemas.Add("A ISO não tem boot\\boot.sdi (arquivo necessário para dar boot).");
            foreach (var n in new[] { "install.wim", "install.esd", "install.swm" })
                if (tem(@"sources\" + n)) { info.ArquivoInstalacao = n; break; }
            if (info.ArquivoInstalacao == "") info.Problemas.Add("A ISO não tem sources\\install.wim nem install.esd (a imagem do Windows).");

            if (tem(@"efi\boot\bootaa64.efi") && !tem(@"efi\boot\bootx64.efi")) info.Arquitetura = "ARM64";
            else if (tem(@"efi\boot\bootia32.efi") && !tem(@"efi\boot\bootx64.efi")) info.Arquitetura = "x86";

            string setup = tem(@"sources\setup.exe") ? Path.Combine(r, @"sources\setup.exe") : (tem("setup.exe") ? Path.Combine(r, "setup.exe") : null);
            if (setup != null)
            {
                try
                {
                    var fv = FileVersionInfo.GetVersionInfo(setup);
                    info.Build = fv.FileBuildPart > 0 ? fv.FileBuildPart : fv.ProductBuildPart;
                }
                catch { }
            }
            info.Idioma = Util.IdiomaDaIso(r);
            string v;
            info.Nome = Util.NomeWindows(info.Build, out v);
            info.Versao = v;

            long total = 0; int n2 = 0;
            foreach (var f in Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; n2++; } catch { }
            }
            info.Bytes = total; info.Arquivos = n2;
        }

        public static bool ArquiteturaCompativel(string arqIso, out string arqPc)
        {
            arqPc = "x64";
            try
            {
                var a = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture;
                arqPc = a == System.Runtime.InteropServices.Architecture.Arm64 ? "ARM64"
                      : a == System.Runtime.InteropServices.Architecture.X86 ? "x86" : "x64";
            }
            catch { }
            if (arqIso == arqPc) return true;
            return false;
        }

        // ------------------------------------------------------------------ Planejamento
        public long TamanhoNecessario(InfoIso iso, int tamanhoGB)
        {
            long t = Math.Max(1, tamanhoGB) * Util.GB;
            long precisa = iso.Bytes + 512 * Util.MB;           // folga para o sistema de arquivos
            while (t < precisa) t += Util.GB;
            return t;
        }

        /// <summary>Confere tudo antes de mexer. Retorna avisos; lança ErroAmigavel se não der.</summary>
        public List<string> Validar(Opcoes o, InfoIso iso, InfoVolume vol, out long tamanho)
        {
            var avisos = new List<string>();
            tamanho = 0;
            if (iso == null || !iso.Valida) throw new ErroAmigavel(iso == null ? "Escolha uma ISO do Windows." : iso.Problemas[0]);
            string arqPc;
            if (!ArquiteturaCompativel(iso.Arquitetura, out arqPc))
                throw new ErroAmigavel("Esta ISO é " + iso.Arquitetura + ", mas este PC é " + arqPc + ". Baixe a ISO " + arqPc + ".");
            if (!string.Equals(vol.SistemaArquivos, "NTFS", StringComparison.OrdinalIgnoreCase))
                throw new ErroAmigavel("A unidade " + vol.Letra + ": precisa ser NTFS (está em " + vol.SistemaArquivos + ").");
            if (Existente() != null)
                throw new ErroAmigavel("Já existe um pendrive virtual neste PC. Use \"Remover\" antes de criar outro.");

            tamanho = TamanhoNecessario(iso, o.TamanhoGB);
            if (tamanho > o.TamanhoGB * Util.GB)
                avisos.Add("A ISO é grande: o pendrive virtual terá " + Util.Tam(tamanho) + " em vez de " + o.TamanhoGB + " GB.");

            long podeDiminuir = vol.Tamanho - vol.TamanhoMin;
            if (podeDiminuir < tamanho + 64 * Util.MB)
                throw new ErroAmigavel("O Windows só deixa tirar " + Util.Tam(Math.Max(0, podeDiminuir)) + " da unidade " + vol.Letra +
                    ": agora, e precisamos de " + Util.Tam(tamanho) + ". Libere espaço (Limpeza de disco) e tente de novo.");
            if (vol.Livre - tamanho < 2 * Util.GB)
                throw new ErroAmigavel("Depois de criar o pendrive virtual sobrariam menos de 2 GB livres em " + vol.Letra + ":. Libere espaço primeiro.");

            if (string.Equals(vol.Estilo, "MBR", StringComparison.OrdinalIgnoreCase))
            {
                if (vol.QtdParticoes >= 4)
                    throw new ErroAmigavel("O disco é MBR e já tem 4 partições (o máximo). Não dá para criar mais uma.");
                if (vol.Offset + vol.Tamanho > 2048L * Util.GB)
                    throw new ErroAmigavel("Em disco MBR não dá para criar partição depois de 2 TB.");
            }
            if (vol.BitLocker)
                avisos.Add("BitLocker ligado em " + vol.Letra + ": a proteção será pausada por 2 reinícios para o boot funcionar.");
            if (string.Equals(vol.Barramento, "USB", StringComparison.OrdinalIgnoreCase))
                avisos.Add("A unidade escolhida está num disco USB. Funciona, mas o ideal é o disco interno.");
            if (!ops.Uefi && iso.Build >= 22000)
                avisos.Add("PC em modo BIOS (Legacy): o instalador do Windows 11 pode recusar este PC (exige UEFI e TPM 2.0).");
            return avisos;
        }

        // ------------------------------------------------------------------ Criar
        public void Criar(Opcoes o, CancellationToken ct)
        {
            var desfazer = new Stack<KeyValuePair<string, Action>>();
            int etapa = 0;
            bool isoMontada = false;
            var estado = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string pastaEstado = o.PastaEstado ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), PastaFerramenta);
            try
            {
                // 0 - verificar
                E(etapa, Nivel.Passo);
                L("Verificando a ISO: " + Path.GetFileName(o.Iso), Nivel.Passo);
                P(0.01, "Abrindo a ISO...");
                var iso = AnalisarIso(o.Iso, manterMontada: true);
                isoMontada = !Directory.Exists(o.Iso) && iso.Raiz != null;
                UltimaIso = iso;
                if (iso.Valida) L(iso.Nome + " " + iso.Versao + " (" + iso.Arquitetura + ") - " + iso.Arquivos + " arquivos, " + Util.Tam(iso.Bytes), Nivel.Ok);
                L("Lendo a unidade " + o.Unidade + ": (pode levar alguns segundos)...");
                P(0.03, "Analisando a unidade " + o.Unidade + ":...");
                var vol = ops.Volume(o.Unidade);
                long tamanho;
                var avisos = Validar(o, iso, vol, out tamanho);
                foreach (var a in avisos) L(a, Nivel.Aviso);
                L("Disco " + vol.Disco + " (" + vol.Estilo + "), " + (ops.Uefi ? "UEFI" : "BIOS/Legacy") + ". Pendrive virtual: " + Util.Tam(tamanho) + ".", Nivel.Ok);
                Falha(o, "verificar");
                E(etapa++, Nivel.Ok);
                ct.ThrowIfCancellationRequested();

                // 1 - backup do BCD
                E(etapa, Nivel.Passo);
                P(0.05, "Guardando cópia do boot...");
                if (!ops.Simulado) Directory.CreateDirectory(pastaEstado);
                string bkp = Path.Combine(pastaEstado, "boot-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bcd");
                ops.ExportarBcd(o.LojaBcd, bkp);
                L("Cópia do boot salva em " + bkp, Nivel.Ok);
                string enumMgr = "";
                try { enumMgr = ops.Bcd(o.LojaBcd, "/enum", "{bootmgr}"); } catch { }
                int? timeoutAntigo = Util.LerTimeout(enumMgr);
                Falha(o, "backup");
                E(etapa++, Nivel.Ok);
                ct.ThrowIfCancellationRequested();

                // 2 - diminuir
                E(etapa, Nivel.Passo);
                if (vol.BitLocker)
                {
                    ops.SuspenderBitLocker(vol.Letra);
                    L("BitLocker pausado por 2 reinícios.", Nivel.Ok);
                }
                long novoTamanho = vol.Tamanho - tamanho;
                novoTamanho -= novoTamanho % Util.MB;
                long tamanhoOriginal = vol.Tamanho;
                P(0.08, "Diminuindo " + o.Unidade + ": em " + Util.Tam(tamanho) + "...");
                L("Diminuindo " + o.Unidade + ": de " + Util.Tam(vol.Tamanho) + " para " + Util.Tam(novoTamanho) + "...", Nivel.Passo);
                ops.Encolher(vol.Disco, vol.Particao, novoTamanho);
                desfazer.Push(new KeyValuePair<string, Action>("Devolvendo o espaço para " + o.Unidade + ":",
                    () => ops.Redimensionar(vol.Disco, vol.Offset, tamanhoOriginal)));
                L(o.Unidade + ": diminuída.", Nivel.Ok);
                Falha(o, "diminuir");
                E(etapa++, Nivel.Ok);
                ct.ThrowIfCancellationRequested();

                // 3 - criar partição
                E(etapa, Nivel.Passo);
                P(0.12, "Criando o pendrive virtual...");
                long offset = vol.Offset + novoTamanho;
                if (offset % Util.MB != 0) offset += Util.MB - offset % Util.MB;
                long tamPart = vol.Offset + tamanhoOriginal - offset;
                tamPart -= tamPart % Util.MB;
                bool mbr = string.Equals(vol.Estilo, "MBR", StringComparison.OrdinalIgnoreCase);
                int numPart;
                char letra = ops.CriarParticao(vol.Disco, offset, tamPart, Rotulo, mbr, out numPart);
                LetraCriada = letra.ToString();
                desfazer.Push(new KeyValuePair<string, Action>("Excluindo o pendrive virtual",
                    () => ops.RemoverParticao(vol.Disco, numPart, letra)));
                string raiz = letra + @":\";
                L("Pendrive virtual criado: " + letra + ": (" + Rotulo + ", " + Util.Tam(tamPart) + ")", Nivel.Ok);
                estado["versao"] = "1";
                estado["data"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                estado["iso"] = Path.GetFileName(o.Iso);
                estado["windows"] = (iso.Nome + " " + iso.Versao).Trim();
                estado["disco"] = vol.Disco.ToString();
                estado["particao"] = numPart.ToString();
                estado["offset"] = offset.ToString();
                estado["tamanho"] = tamPart.ToString();
                estado["letra"] = letra.ToString();
                estado["unidadeOrigem"] = o.Unidade.ToString();
                estado["offsetOrigem"] = vol.Offset.ToString();
                estado["uefi"] = ops.Uefi ? "1" : "0";
                Falha(o, "particao");
                E(etapa++, Nivel.Ok);
                ct.ThrowIfCancellationRequested();

                // 4 - copiar ISO
                E(etapa, Nivel.Passo);
                L("Copiando " + iso.Arquivos + " arquivos (" + Util.Tam(iso.Bytes) + ")...", Nivel.Passo);
                CopiarTudo(iso.Raiz, raiz, iso.Bytes, ct, o);
                L("Arquivos da ISO copiados.", Nivel.Ok);
                if (isoMontada) { try { ops.DesmontarIso(o.Iso); isoMontada = false; } catch { } }
                E(etapa++, Nivel.Ok);
                ct.ThrowIfCancellationRequested();

                // 5 - instalação personalizada (arquivo de resposta)
                E(etapa, Nivel.Passo);
                var pers = o.Personalizacao;
                if (pers != null && pers.Ativa)
                {
                    P(0.925, "Criando o arquivo de resposta (autounattend.xml)...");
                    if (!ops.Simulado) GeradorResposta.GravarTudo(raiz, pers, iso);
                    L("Arquivo de resposta criado: conta \"" + pers.Usuario + "\", " + pers.Otimizacoes.Count + " otimizações, " + pers.Programas.Count + " programas.", Nivel.Ok);
                }
                else L("Instalação padrão (sem arquivo de resposta).", Nivel.Info);
                // O instalador (X:\sources\setup.exe) procura "$WINDOWS.~BT\Sources" em todas as unidades e, se achar
                // (resto de atualização do Windows Update), pergunta "Parece que você iniciou uma atualização...".
                // Um script de partida dentro do boot.wim tira essas pastas do caminho, copia o arquivo de resposta
                // da raiz do pendrive virtual e só então abre o instalador.
                P(0.93, "Preparando a partida do instalador (leva 1 a 2 minutos)...");
                L("Preparando o instalador: limpeza de atualizações pendentes e leitura do arquivo de resposta da raiz...", Nivel.Passo);
                bool comResposta = pers != null && pers.Ativa;
                try
                {
                    string pastaPartida = Path.Combine(Path.GetTempPath(), "xpv-partida-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    if (!ops.Simulado)
                    {
                        string sys32 = Path.Combine(pastaPartida, @"Windows\System32");
                        Directory.CreateDirectory(sys32);
                        File.WriteAllText(Path.Combine(sys32, "winpeshl.ini"), TextoWinpeshl(), Encoding.ASCII);
                        File.WriteAllText(Path.Combine(sys32, ArquivoPartida), TextoPartida(), Encoding.ASCII);
                    }
                    int idx = ops.InjetarNoBootWim(Path.Combine(raiz, @"sources\boot.wim"), pastaPartida);
                    if (!ops.Simulado) { try { Directory.Delete(pastaPartida, true); } catch { } }
                    L("Instalador preparado (imagem " + idx + ")." + (comResposta ? " O arquivo de resposta fica na raiz do pendrive virtual." : ""), Nivel.Ok);
                    estado["resposta"] = comResposta ? "raiz" : "padrao";
                    E(etapa++, Nivel.Ok);
                }
                catch (Exception ex)
                {
                    L("Não consegui preparar o boot.wim (" + ex.Message + "). Se o instalador perguntar \"Parece que você iniciou uma atualização\", clique em NÃO.", Nivel.Aviso);
                    estado["resposta"] = "falhou";
                    E(etapa++, Nivel.Aviso);
                }
                Falha(o, "resposta");
                ct.ThrowIfCancellationRequested();

                // 6 - backup da ferramenta
                E(etapa, Nivel.Passo);
                P(0.93, "Salvando a ferramenta no pendrive virtual...");
                string pastaF = Path.Combine(raiz, PastaFerramenta);
                if (!ops.Simulado)
                {
                    Directory.CreateDirectory(pastaF);
                    string exe = o.CaminhoFerramenta ?? Process.GetCurrentProcess().MainModule.FileName;
                    if (File.Exists(exe)) File.Copy(exe, Path.Combine(pastaF, "XerifePenVirtual.exe"), true);
                    File.WriteAllText(Path.Combine(raiz, "LEIA-ME - PENDRIVE VIRTUAL.txt"), TextoLeiaMe(letra), new UTF8Encoding(true));
                    File.WriteAllText(Path.Combine(raiz, "INSTALAR.cmd"), TextoInstalarCmd(), new UTF8Encoding(false));
                    File.WriteAllText(Path.Combine(raiz, "PENVIRTUAL.TAG"), "Xerife PenVirtual", Encoding.ASCII);
                }
                else ops.Esperar(700);
                L("Ferramenta salva em " + pastaF + " (use para remover o pendrive virtual depois).", Nivel.Ok);
                Falha(o, "ferramenta");
                E(etapa++, Nivel.Ok);

                // 7 - BCD
                E(etapa, Nivel.Passo);
                try
                {
                    var restos = ops.LimparAtualizacaoPendente();
                    if (restos.Count > 0) L("Apagados restos de atualização do Windows Update (" + string.Join(", ", restos) + "). Assim o instalador não pergunta \"Parece que você iniciou uma atualização\".", Nivel.Ok);
                }
                catch (Exception ex) { L("Não consegui apagar restos de atualização do Windows (" + ex.Message + "). O instalador vai tirá-los do caminho sozinho.", Nivel.Aviso); }
                P(0.96, "Criando a entrada \"" + NomeBoot + "\" no boot...");
                CriarBoot(o, letra, estado, timeoutAntigo, desfazer);
                Falha(o, "boot");
                UltimoEstado = estado;
                if (!ops.Simulado)
                {
                    Util.GravarIni(Path.Combine(pastaF, ArquivoEstado), estado);
                    Util.GravarIni(Path.Combine(pastaEstado, ArquivoEstado), estado);
                    File.WriteAllText(Path.Combine(raiz, "INSTALAR DE NOVO.cmd"), TextoInstalarDeNovo(GuidSistema), new UTF8Encoding(false));
                }
                E(etapa++, Nivel.Ok);
                P(1, "Pronto!");
                L("Tudo pronto! No próximo reinício o PC entra direto na \"" + NomeBoot + "\".", Nivel.Ok);
            }
            catch (Exception ex)
            {
                E(etapa, Nivel.Erro);
                bool cancelado = ex is OperationCanceledException;
                L(cancelado ? "Cancelado. Desfazendo o que foi feito..." : "Erro: " + ex.Message, Nivel.Erro);
                if (isoMontada) { try { ops.DesmontarIso(o.Iso); } catch { } }
                while (desfazer.Count > 0)
                {
                    var d = desfazer.Pop();
                    try { L(d.Key + "...", Nivel.Passo); d.Value(); L(d.Key + ": feito.", Nivel.Ok); }
                    catch (Exception e2) { L(d.Key + ": falhou (" + e2.Message + ")", Nivel.Erro); }
                }
                if (!ops.Simulado) { try { File.Delete(Path.Combine(pastaEstado, ArquivoEstado)); } catch { } }
                L(cancelado ? "Tudo desfeito. Nada foi alterado." : "Tudo foi desfeito. O PC ficou como estava.", Nivel.Aviso);
                if (cancelado) throw;
                throw new ErroAmigavel(ex.Message);
            }
        }

        static void Falha(Opcoes o, string onde)
        {
            if (string.Equals(o.FalharEm, onde, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Falha simulada na etapa \"" + onde + "\" (teste).");
        }

        void CopiarTudo(string origem, string destino, long total, CancellationToken ct, Opcoes o)
        {
            long feito = 0;
            var rel = Stopwatch.StartNew();
            var arquivos = Directory.EnumerateFiles(origem, "*", SearchOption.AllDirectories).ToList();
            int i = 0;
            foreach (var f in arquivos)
            {
                ct.ThrowIfCancellationRequested();
                string r = f.Substring(origem.TrimEnd('\\').Length).TrimStart('\\');
                string alvo = Path.Combine(destino, r);
                if (!ops.Simulado) Directory.CreateDirectory(Path.GetDirectoryName(alvo));
                long base0 = feito;
                string nome = Path.GetFileName(f);
                ops.CopiarArquivo(f, alvo, b =>
                {
                    long agora = base0 + b;
                    double s = rel.Elapsed.TotalSeconds;
                    double vel = s > 0.3 ? agora / s : 0;
                    string eta = vel > 0 ? TimeSpan.FromSeconds((total - agora) / vel).ToString(@"m\:ss") : "--:--";
                    P(0.15 + 0.77 * (total > 0 ? agora / (double)total : 1),
                      nome + "  •  " + Util.Tam(agora) + " de " + Util.Tam(total) + "  •  " + (vel > 0 ? Util.Tam((long)vel) + "/s" : "") + "  •  falta " + eta);
                }, ct);
                feito = base0 + SafeLen(f);
                if (!ops.Simulado) { try { File.SetAttributes(alvo, FileAttributes.Normal); } catch { } }
                i++;
                if (i == arquivos.Count / 2) Falha(o, "copia");
            }
            if (arquivos.Count < 2) Falha(o, "copia");
        }

        static long SafeLen(string f) { try { return new FileInfo(f).Length; } catch { return 0; } }

        void CriarBoot(Opcoes o, char letra, Dictionary<string, string> estado, int? timeoutAntigo, Stack<KeyValuePair<string, Action>> desfazer)
        {
            string loja = o.LojaBcd;
            string saida = ops.Bcd(loja, "/create", "/d", MarcaDispositivo, "/device");
            string dev = Util.AchaGuid(saida);
            if (dev == null) throw new Exception("bcdedit não devolveu o identificador do dispositivo: " + saida);
            GuidDispositivo = dev;
            estado["guidDev"] = dev;
            desfazer.Push(new KeyValuePair<string, Action>("Apagando dispositivo do boot", () => ops.Bcd(loja, "/delete", dev, "/f")));
            ops.Bcd(loja, "/set", dev, "ramdisksdidevice", "partition=" + letra + ":");
            ops.Bcd(loja, "/set", dev, "ramdisksdipath", @"\boot\boot.sdi");

            saida = ops.Bcd(loja, "/create", "/d", NomeBoot, "/application", "osloader");
            string os = Util.AchaGuid(saida);
            if (os == null) throw new Exception("bcdedit não devolveu o identificador da entrada: " + saida);
            GuidSistema = os;
            estado["guidOs"] = os;
            desfazer.Push(new KeyValuePair<string, Action>("Apagando a entrada \"" + NomeBoot + "\"", () => ops.Bcd(loja, "/delete", os, "/cleanup")));
            string ram = "ramdisk=[" + letra + @":]\sources\boot.wim," + dev;
            ops.Bcd(loja, "/set", os, "device", ram);
            ops.Bcd(loja, "/set", os, "osdevice", ram);
            ops.Bcd(loja, "/set", os, "path", ops.Uefi ? @"\windows\system32\boot\winload.efi" : @"\windows\system32\boot\winload.exe");
            ops.Bcd(loja, "/set", os, "systemroot", @"\windows");
            ops.Bcd(loja, "/set", os, "winpe", "yes");
            ops.Bcd(loja, "/set", os, "detecthal", "yes");
            ops.Bcd(loja, "/set", os, "locale", "pt-BR");
            // Igual ao winboot: a entrada vai para o FIM do menu de boot e o padrão continua sendo o Windows atual.
            // Nada de "bootsequence" (próximo reinício forçado): em alguns PCs ele não é apagado e o PC volta para o
            // instalador no reinício do meio da instalação ("Parece que você iniciou uma atualização").
            ops.Bcd(loja, "/displayorder", os, "/addlast");
            if (timeoutAntigo.HasValue) estado["timeoutAntigo"] = timeoutAntigo.Value.ToString();
            ops.Bcd(loja, "/timeout", "30");
            desfazer.Push(new KeyValuePair<string, Action>("Voltando o tempo do menu de boot", () => ops.Bcd(loja, "/timeout", (timeoutAntigo ?? 0).ToString())));
            L("Entrada \"" + NomeBoot + "\" criada " + os + " → " + ram + " (no menu de boot, 30 segundos para escolher)", Nivel.Ok);
        }

        /// <summary>Garante que a entrada está no menu de boot (sem forçar o próximo reinício).</summary>
        public void BootProximaVez(string loja, string guidOs)
        {
            ops.Bcd(loja, "/displayorder", guidOs, "/addlast");
        }

        // ------------------------------------------------------------------ Localizar / Remover
        public InfoPenVirtual Existente()
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    if (!d.IsReady) continue;
                    string est = Path.Combine(d.RootDirectory.FullName, PastaFerramenta, ArquivoEstado);
                    bool marca = string.Equals(d.VolumeLabel, Rotulo, StringComparison.OrdinalIgnoreCase) || File.Exists(est);
                    if (!marca) continue;
                    var info = new InfoPenVirtual
                    {
                        Letra = d.Name[0],
                        Raiz = d.RootDirectory.FullName,
                        Estado = Util.LerIni(est),
                        Tamanho = d.TotalSize,
                    };
                    string w; info.Estado.TryGetValue("windows", out w);
                    info.Descricao = info.Letra + ": • " + Util.Tam(d.TotalSize) + (string.IsNullOrEmpty(w) ? "" : " • " + w);
                    return info;
                }
                catch { }
            }
            return null;
        }

        public InfoPenVirtual Existente(char letra)
        {
            var info = Existente();
            return info != null && char.ToUpperInvariant(info.Letra) == char.ToUpperInvariant(letra) ? info : null;
        }

        public void Remover(InfoPenVirtual pv, string loja)
        {
            int etapa = 0;
            try
            {
                E(etapa, Nivel.Passo);
                P(0.05, "Localizando o pendrive virtual...");
                string exeAtual = "";
                try { exeAtual = Process.GetCurrentProcess().MainModule.FileName; } catch { }
                if (!ops.Simulado && exeAtual.StartsWith(pv.Raiz, StringComparison.OrdinalIgnoreCase))
                    throw new ErroAmigavel("A ferramenta está rodando de dentro do pendrive virtual. Abra-a de novo pelo atalho (ela se copia sozinha para fora).");
                var vol = ops.Volume(pv.Letra);
                var parts = ops.Particoes(vol.Disco);
                var anterior = parts.Where(p => p.Numero != vol.Particao && p.Fim <= vol.Offset && vol.Offset - p.Fim < 2 * Util.MB)
                                    .OrderByDescending(p => p.Fim).FirstOrDefault();
                L("Pendrive virtual " + pv.Letra + ": no disco " + vol.Disco + ", partição " + vol.Particao + " (" + Util.Tam(vol.Tamanho) + ").", Nivel.Ok);
                if (anterior != null)
                    L("O espaço volta para " + (anterior.Letra != '\0' ? anterior.Letra + ":" : "a partição " + anterior.Numero) + ".", Nivel.Info);
                E(etapa++, Nivel.Ok);

                // BCD
                E(etapa, Nivel.Passo);
                P(0.25, "Apagando a entrada de boot...");
                int apagadas = ApagarBoot(pv, loja);
                L(apagadas > 0 ? "Entrada \"" + NomeBoot + "\" apagada do boot." : "Não havia entrada de boot (normal se o Windows já foi reinstalado).", Nivel.Ok);
                E(etapa++, Nivel.Ok);

                // partição
                E(etapa, Nivel.Passo);
                P(0.5, "Excluindo a partição " + pv.Letra + ":...");
                ops.RemoverParticao(vol.Disco, vol.Particao, pv.Letra);
                L("Partição excluída.", Nivel.Ok);
                E(etapa++, Nivel.Ok);

                // estender
                E(etapa, Nivel.Passo);
                P(0.75, "Devolvendo o espaço...");
                if (anterior != null)
                {
                    ops.Redimensionar(vol.Disco, anterior.Offset, 0);
                    L("Espaço devolvido para " + (anterior.Letra != '\0' ? anterior.Letra + ":" : "a partição " + anterior.Numero) + ". Unidade unificada!", Nivel.Ok);
                    E(etapa++, Nivel.Ok);
                }
                else
                {
                    L("A partição antes dela não está colada, então o espaço ficou livre (não alocado). Você pode usá-lo no Gerenciamento de Disco.", Nivel.Aviso);
                    E(etapa++, Nivel.Aviso);
                }
                try
                {
                    string pe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), PastaFerramenta, ArquivoEstado);
                    if (!ops.Simulado && File.Exists(pe)) File.Delete(pe);
                }
                catch { }
                P(1, "Pronto!");
            }
            catch (Exception ex)
            {
                E(etapa, Nivel.Erro);
                L("Erro: " + ex.Message, Nivel.Erro);
                throw ex is ErroAmigavel ? ex : new ErroAmigavel(ex.Message);
            }
        }

        int ApagarBoot(InfoPenVirtual pv, string loja)
        {
            var guids = new HashSet<string>();
            string g;
            if (pv.Estado.TryGetValue("guidOs", out g) && g != null) guids.Add(g.ToLowerInvariant());
            if (pv.Estado.TryGetValue("guidDev", out g) && g != null) guids.Add(g.ToLowerInvariant());
            // procura também pela marca, caso o estado tenha se perdido
            try
            {
                var blocos = Util.BlocosBcd(ops.Bcd(loja, "/enum", "all"));
                var devs = blocos.Where(b => b.Contains(MarcaDispositivo)).Select(Util.AchaGuid).Where(x => x != null).ToList();
                foreach (var d in devs) guids.Add(d);
                foreach (var b in blocos)
                    if (devs.Any(d => b.ToLowerInvariant().Contains(d)) || (b.Contains(NomeBoot) && b.ToLowerInvariant().Contains("boot.wim")))
                    {
                        var x = Util.AchaGuid(b); if (x != null) guids.Add(x);
                    }
            }
            catch { }
            int n = 0;
            // primeiro as entradas de sistema, depois o dispositivo
            foreach (var x in guids.OrderBy(x => pv.Estado.ContainsKey("guidDev") && pv.Estado["guidDev"].ToLowerInvariant() == x ? 1 : 0))
            {
                try { ops.Bcd(loja, "/delete", x, "/f"); n++; } catch { }
            }
            string t;
            if (pv.Estado.TryGetValue("timeoutAntigo", out t) && n > 0)
            {
                try { ops.Bcd(loja, "/timeout", t); } catch { }
            }
            return n;
        }

        // ------------------------------------------------------------------ textos
        static string TextoLeiaMe(char letra)
        {
            return
"XERIFE PENVIRTUAL - PENDRIVE VIRTUAL DE INSTALAÇÃO DO WINDOWS\r\n" +
"=============================================================\r\n\r\n" +
"NÃO APAGUE ESTA PARTIÇÃO durante a instalação do Windows!\r\n" +
"Na tela \"Onde deseja instalar o Windows?\", ela aparece com o nome\r\n" +
"\"" + Rotulo + "\". Deixe-a como está.\r\n\r\n" +
"Você pode excluir/formatar as outras partições do disco (a do Windows antigo).\r\n\r\n" +
"COMO USAR\r\n" +
" 1. Reinicie o PC. No menu azul (30 segundos), escolha \"" + NomeBoot + "\".\r\n" +
" 2. Siga a instalação normalmente, como se fosse um pendrive.\r\n" +
" 3. Quando a instalação reiniciar o PC, NÃO escolha nada: ele segue sozinho para o Windows novo.\r\n\r\n" +
"PRECISA ENTRAR NA INSTALAÇÃO DE NOVO?\r\n" +
" Clique com o botão direito em \"INSTALAR DE NOVO.cmd\" (nesta unidade) >\r\n" +
" Executar como administrador. No menu azul, escolha \"" + NomeBoot + "\".\r\n" +
" Sem Windows funcionando? Na tela de erro da instalação, aperte Shift+F10 e rode o\r\n" +
" mesmo arquivo pela letra desta unidade (ex.: \"D:\\INSTALAR DE NOVO.cmd\").\r\n\r\n" +
"SE O INSTALADOR PEDIR UM DRIVER / NÃO ACHAR OS ARQUIVOS\r\n" +
" Aperte Shift+F10 e digite:  for %d in (C D E F G H I J K L M N O P Q R S T U V W Y Z) do @if exist %d:\\PENVIRTUAL.TAG %d:\\setup.exe\r\n\r\n" +
"DEPOIS DE INSTALAR\r\n" +
" Abra " + PastaFerramenta + "\\XerifePenVirtual.exe (nesta unidade) e clique em\r\n" +
" \"Remover pendrive virtual\" para apagar esta partição e devolver o espaço ao C:.\r\n\r\n" +
"Criado por Xerife Tech\r\n";
        }

        static string TextoInstalarDeNovo(string guid)
        {
            return "@echo off\r\nrem Xerife PenVirtual: poe a Instalacao do Windows no menu de boot (precisa de administrador)\r\n" +
                   "bcdedit /displayorder " + guid + " /addlast >nul 2>&1\r\n" +
                   "if errorlevel 1 (echo Nao deu certo. Execute como administrador. & pause & exit /b 1)\r\n" +
                   "rem restos de atualizacao do Windows Update fazem o instalador perguntar \"Parece que voce iniciou uma atualizacao\"\r\n" +
                   "for %%d in (C D E F G H I J K L M N O P Q R S T U V W Y Z) do for %%p in (\"$WINDOWS.~BT\" \"$Windows.~WS\") do if exist \"%%d:\\%%~p\" (attrib -h -s -r \"%%d:\\%%~p\" >nul 2>&1 & takeown /f \"%%d:\\%%~p\" /r /d s >nul 2>&1 & icacls \"%%d:\\%%~p\" /grant *S-1-5-32-544:F /t /c /q >nul 2>&1 & rd /s /q \"%%d:\\%%~p\" >nul 2>&1)\r\n" +
                   "bcdedit /timeout 30 >nul 2>&1\r\n" +
                   "echo O PC vai reiniciar em 10 segundos. No menu azul, escolha: Instalacao do Windows\r\n" +
                   "shutdown /r /t 10\r\n";
        }

        public const string ArquivoPartida = "xpv-partida.cmd";

        /// <summary>winpeshl.ini do boot.wim: em vez de abrir o setup direto, roda o script de partida.</summary>
        public static string TextoWinpeshl()
        {
            return "[LaunchApps]\r\n%SYSTEMROOT%\\System32\\cmd.exe, /c %SYSTEMROOT%\\System32\\" + ArquivoPartida + "\r\n";
        }

        /// <summary>Script que roda no WinPE antes do instalador (ASCII, sem acentos).</summary>
        public static string TextoPartida()
        {
            const string letras = "C D E F G H I J K L M N O P Q R S T U V W Y Z";
            return
"@echo off\r\n" +
"rem Xerife PenVirtual - partida do instalador do Windows\r\n" +
"title Xerife PenVirtual\r\n" +
"echo Preparando a instalacao do Windows...\r\n" +
"wpeinit\r\n" +
"rem 1) Se ja existe uma instalacao do Windows PELA METADE em algum disco, o PC voltou para o instalador\r\n" +
"rem    no reinicio do meio da instalacao. Abrir o instalador de novo mostraria \"Parece que voce iniciou uma\r\n" +
"rem    atualizacao...\". Em vez disso: aponta o boot para o Windows novo e reinicia (a instalacao continua).\r\n" +
"set \"XPV_CONT=\"\r\n" +
"for %%d in (" + letras + ") do if exist \"%%d:\\Windows\\System32\\config\\SYSTEM\" call :verificar %%d\r\n" +
"if defined XPV_CONT goto continuar\r\n" +
"rem    Nenhuma instalacao pela metade: restos do Windows Update ($WINDOWS.~BT) tambem fazem o instalador\r\n" +
"rem    fazer a mesma pergunta. Tira essas pastas do caminho (renomeia).\r\n" +
"for %%d in (" + letras + ") do (\r\n" +
"  if exist \"%%d:\\$WINDOWS.~BT\\Sources\" (\r\n" +
"    if exist \"%%d:\\$WINDOWS.~BT-xpv-antigo\" rd /s /q \"%%d:\\$WINDOWS.~BT-xpv-antigo\"\r\n" +
"    ren \"%%d:\\$WINDOWS.~BT\" \"$WINDOWS.~BT-xpv-antigo\" || rd /s /q \"%%d:\\$WINDOWS.~BT\"\r\n" +
"  )\r\n" +
"  if exist \"%%d:\\$Windows.~WS\\Sources\" (\r\n" +
"    if exist \"%%d:\\$Windows.~WS-xpv-antigo\" rd /s /q \"%%d:\\$Windows.~WS-xpv-antigo\"\r\n" +
"    ren \"%%d:\\$Windows.~WS\" \"$Windows.~WS-xpv-antigo\" || rd /s /q \"%%d:\\$Windows.~WS\"\r\n" +
"  )\r\n" +
")\r\n" +
"rem 2) Arquivo de resposta: fica na raiz do pendrive virtual; copia para X:\\ (onde o instalador procura)\r\n" +
"for %%d in (" + letras + ") do if exist \"%%d:\\PENVIRTUAL.TAG\" if exist \"%%d:\\autounattend.xml\" copy /y \"%%d:\\autounattend.xml\" X:\\autounattend.xml >nul\r\n" +
"rem 3) Abre o instalador e espera ele terminar\r\n" +
"start \"\" /wait X:\\sources\\setup.exe\r\n" +
":espera\r\n" +
"tasklist /fi \"imagename eq setup.exe\" | find /i \"setup.exe\" >nul && (ping -n 6 127.0.0.1 >nul & goto espera)\r\n" +
"tasklist /fi \"imagename eq SetupHost.exe\" | find /i \"SetupHost.exe\" >nul && (ping -n 6 127.0.0.1 >nul & goto espera)\r\n" +
"wpeutil reboot\r\n" +
"exit /b\r\n" +
"\r\n" +
":verificar\r\n" +
"reg load HKLM\\XPVSYS \"%1:\\Windows\\System32\\config\\SYSTEM\" >nul 2>&1 || exit /b\r\n" +
"reg query HKLM\\XPVSYS\\Setup /v SystemSetupInProgress 2>nul | find \"0x1\" >nul && set \"XPV_CONT=%1\"\r\n" +
"reg query HKLM\\XPVSYS\\Setup /v OOBEInProgress 2>nul | find \"0x1\" >nul && set \"XPV_CONT=%1\"\r\n" +
"reg query HKLM\\XPVSYS\\Setup /v CmdLine 2>nul | find /i \"windeploy\" >nul && set \"XPV_CONT=%1\"\r\n" +
"reg unload HKLM\\XPVSYS >nul 2>&1\r\n" +
"exit /b\r\n" +
"\r\n" +
":continuar\r\n" +
"echo.\r\n" +
"echo A instalacao do Windows ja comecou neste PC (unidade %XPV_CONT%:). Continuando de onde parou...\r\n" +
"bcdboot %XPV_CONT%:\\Windows >nul 2>&1\r\n" +
"bcdedit /deletevalue {bootmgr} bootsequence >nul 2>&1\r\n" +
"for %%d in (" + letras + ") do if exist \"%%d:\\" + PastaFerramenta + "\\" + ArquivoEstado + "\" for /f \"tokens=1,* delims==\" %%a in ('type \"%%d:\\" + PastaFerramenta + "\\" + ArquivoEstado + "\"') do if /i \"%%a\"==\"guidOs\" bcdedit /displayorder %%b /remove >nul 2>&1\r\n" +
"ping -n 4 127.0.0.1 >nul\r\n" +
"wpeutil reboot\r\n";
        }

        static string TextoInstalarCmd()
        {
            return "@echo off\r\nrem Abre o instalador do Windows a partir do pendrive virtual (use no Shift+F10 se precisar)\r\n" +
                   "for %%d in (C D E F G H I J K L M N O P Q R S T U V W Y Z) do if exist %%d:\\PENVIRTUAL.TAG (start \"\" %%d:\\setup.exe & exit /b)\r\n";
        }
    }
}
