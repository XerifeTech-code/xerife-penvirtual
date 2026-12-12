using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PenVirtual
{
    /// <summary>Operações de verdade (PowerShell Storage + bcdedit).</summary>
    public class OpsReal : IOps
    {
        public bool Simulado { get { return false; } }
        public Action<string> Rastro;   // registra cada comando (log técnico)

        [DllImport("kernel32.dll")]
        static extern bool GetFirmwareType(ref int tipo);

        bool? uefi;
        public bool Uefi
        {
            get
            {
                if (uefi == null)
                {
                    int t = 0;
                    try { GetFirmwareType(ref t); } catch { }
                    uefi = t == 2;
                }
                return uefi.Value;
            }
        }

        static string Q(string s) { return "'" + (s ?? "").Replace("'", "''") + "'"; }

        public static string Sys(string exe)
        {
            string w = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string p = Path.Combine(w, "System32", exe);
            if (!Environment.Is64BitProcess && Environment.Is64BitOperatingSystem) p = Path.Combine(w, "Sysnative", exe);
            return p;
        }

        public string Executar(string exe, string args, out int codigo, int timeoutMs = 600000)
        {
            if (Rastro != null) Rastro("> " + Path.GetFileName(exe) + " " + (args.Length > 300 ? args.Substring(0, 300) + "..." : args));
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            if (Path.GetFileName(exe).Equals("bcdedit.exe", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(exe).Equals("mountvol.exe", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(exe).Equals("manage-bde.exe", StringComparison.OrdinalIgnoreCase))
            {
                // ferramentas de console antigas escrevem na página de código OEM
                var oem = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                psi.StandardOutputEncoding = oem; psi.StandardErrorEncoding = oem;
            }
            using (var p = Process.Start(psi))
            {
                var err = new StringBuilder();
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                string outp = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } throw new Exception(Path.GetFileName(exe) + " demorou demais."); }
                p.WaitForExit();
                codigo = p.ExitCode;
                string tudo = (outp + "\n" + err).Trim();
                if (Rastro != null && tudo.Length > 0) Rastro("  " + tudo.Replace("\n", "\n  "));
                return codigo == 0 ? outp : tudo;
            }
        }

        public string Ps(string script, int timeoutMs = 900000)
        {
            string tudo = "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8\n" +
                          "try {\n" + script + "\n} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
            string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(tudo));
            int c;
            var saida = Executar(Sys(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64, out c, timeoutMs);
            if (c != 0) throw new Exception(LimparErro(saida));
            return saida;
        }

        static string LimparErro(string s)
        {
            var linhas = (s ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            return linhas.Count == 0 ? "erro desconhecido" : string.Join(" ", linhas.Take(3));
        }

        static Dictionary<string, string> Chaves(string saida)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in (saida ?? "").Split('\n'))
            {
                int i = l.IndexOf('=');
                if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            return d;
        }

        static long N(Dictionary<string, string> d, string k) { string v; long r; return d.TryGetValue(k, out v) && long.TryParse(v, out r) ? r : 0; }

        public InfoVolume Volume(char letra)
        {
            string s = @"
$p = Get-Partition -DriveLetter {L}
$d = Get-Disk -Number $p.DiskNumber
$v = Get-Volume -DriveLetter {L}
$s = Get-PartitionSupportedSize -DriveLetter {L}
'DISCO=' + $p.DiskNumber
'PART=' + $p.PartitionNumber
'OFFSET=' + $p.Offset
'TAM=' + $p.Size
'MIN=' + $s.SizeMin
'MAX=' + $s.SizeMax
'LIVRE=' + $v.SizeRemaining
'FS=' + $v.FileSystem
'ROTULO=' + $v.FileSystemLabel
'ESTILO=' + $d.PartitionStyle
'BUS=' + $d.BusType
'NOMEDISCO=' + $d.FriendlyName
'TAMDISCO=' + $d.Size
'BOOT=' + $p.IsBoot
'NPART=' + @(Get-Partition -DiskNumber $p.DiskNumber).Count
try { $e = Get-CimInstance -Namespace root/cimv2/Security/MicrosoftVolumeEncryption -ClassName Win32_EncryptableVolume -Filter ""DriveLetter='{L}:'"" -ErrorAction Stop; 'BITLOCKER=' + $e.ProtectionStatus } catch { 'BITLOCKER=0' }
".Replace("{L}", char.ToUpperInvariant(letra).ToString());
            var d = Chaves(Ps(s));
            string v;
            return new InfoVolume
            {
                Letra = char.ToUpperInvariant(letra),
                Disco = (int)N(d, "DISCO"),
                Particao = (int)N(d, "PART"),
                Offset = N(d, "OFFSET"),
                Tamanho = N(d, "TAM"),
                TamanhoMin = N(d, "MIN"),
                TamanhoMax = N(d, "MAX"),
                Livre = N(d, "LIVRE"),
                TamanhoDisco = N(d, "TAMDISCO"),
                SistemaArquivos = d.TryGetValue("FS", out v) ? v : "",
                Rotulo = d.TryGetValue("ROTULO", out v) ? v : "",
                Estilo = d.TryGetValue("ESTILO", out v) ? v : "",
                Barramento = d.TryGetValue("BUS", out v) ? v : "",
                NomeDisco = d.TryGetValue("NOMEDISCO", out v) ? v : "",
                EhSistema = d.TryGetValue("BOOT", out v) && v.Equals("True", StringComparison.OrdinalIgnoreCase),
                QtdParticoes = (int)N(d, "NPART"),
                BitLocker = N(d, "BITLOCKER") == 1,
            };
        }

        public List<InfoParticao> Particoes(int disco)
        {
            var saida = Ps(@"Get-Partition -DiskNumber " + disco + @" | ForEach-Object { 'P|' + $_.PartitionNumber + '|' + $_.Offset + '|' + $_.Size + '|' + $(if ([string]$_.DriveLetter -match '^[A-Za-z]$') { $_.DriveLetter } else { '' }) + '|' + $_.Type }");
            var lista = new List<InfoParticao>();
            foreach (var l in saida.Split('\n'))
            {
                var c = l.Trim().Split('|');
                if (c.Length < 6 || c[0] != "P") continue;
                lista.Add(new InfoParticao
                {
                    Numero = int.Parse(c[1]),
                    Offset = long.Parse(c[2]),
                    Tamanho = long.Parse(c[3]),
                    Letra = c[4].Length == 1 ? char.ToUpperInvariant(c[4][0]) : '\0',
                    Tipo = c[5],
                });
            }
            return lista;
        }

        public string MontarIso(string iso, out bool montouAgora)
        {
            var d = Chaves(Ps(@"
$i = Get-DiskImage -ImagePath {P}
$novo = 0
if (-not $i.Attached) { $i = Mount-DiskImage -ImagePath {P} -StorageType ISO -PassThru; $novo = 1 }
$l = $null
for ($k = 0; $k -lt 30 -and -not $l; $k++) { $l = ($i | Get-Volume -ErrorAction SilentlyContinue).DriveLetter; if (-not $l) { Start-Sleep -Milliseconds 300; $i = Get-DiskImage -ImagePath {P} } }
'LETRA=' + $l
'NOVO=' + $novo".Replace("{P}", Q(iso))));
            montouAgora = N(d, "NOVO") == 1;
            string l;
            if (!d.TryGetValue("LETRA", out l) || l.Length != 1) throw new ErroAmigavel("O Windows montou a ISO mas não deu uma letra para ela.");
            return l + @":\";
        }

        public void DesmontarIso(string iso)
        {
            Ps("Dismount-DiskImage -ImagePath " + Q(iso) + " | Out-Null");
        }

        /// <summary>Apaga restos de atualização do Windows Update ($WINDOWS.~BT / $Windows.~WS) das unidades fixas.
        /// Com eles no disco, o instalador pergunta "Parece que você iniciou uma atualização...". Devolve o que tirou.</summary>
        public List<string> LimparAtualizacaoPendente()
        {
            var feito = new List<string>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try { if (d.DriveType != DriveType.Fixed || !d.IsReady) continue; } catch { continue; }
                foreach (var nome in new[] { "$WINDOWS.~BT", "$Windows.~WS" })
                {
                    string p = Path.Combine(d.RootDirectory.FullName, nome);
                    if (!Directory.Exists(p)) continue;
                    int c;
                    try
                    {
                        Executar(Sys("cmd.exe"), "/c attrib -h -s -r \"" + p + "\" & takeown /f \"" + p + "\" /r /d s >nul 2>&1 & icacls \"" + p + "\" /grant *S-1-5-32-544:F /t /c /q >nul 2>&1 & rd /s /q \"" + p + "\"", out c);
                    }
                    catch { }
                    if (Directory.Exists(p)) { try { Directory.Move(p, p + "-xpv-antigo-" + DateTime.Now.ToString("yyyyMMddHHmmss")); } catch { } }
                    if (!Directory.Exists(p)) feito.Add(p);
                }
            }
            return feito;
        }

        public void Encolher(int disco, int particao, long novoTamanho)
        {
            Ps("Resize-Partition -DiskNumber " + disco + " -PartitionNumber " + particao + " -Size " + novoTamanho);
        }

        public char CriarParticao(int disco, long offset, long tamanho, string rotulo, bool mbr, out int numero)
        {
            char letra = LetraLivre();
            string s = @"
$n = New-Partition -DiskNumber {D} -Offset {O} -Size {S} {T}
$null = Format-Volume -Partition $n -FileSystem NTFS -NewFileSystemLabel {R} -Confirm:$false -Force
Set-Partition -DiskNumber {D} -PartitionNumber $n.PartitionNumber -NewDriveLetter {L}
'PART=' + $n.PartitionNumber"
                .Replace("{D}", disco.ToString()).Replace("{O}", offset.ToString()).Replace("{S}", tamanho.ToString())
                .Replace("{T}", mbr ? "-MbrType IFS" : "-GptType '{ebd0a0a2-b9e5-4433-87c0-68b6b72699c7}'")
                .Replace("{R}", Q(rotulo)).Replace("{L}", letra.ToString());
            var d = Chaves(Ps(s));
            numero = (int)N(d, "PART");
            for (int i = 0; i < 20 && !Directory.Exists(letra + @":\"); i++) Thread.Sleep(250);
            if (!Directory.Exists(letra + @":\")) throw new Exception("A partição foi criada mas a letra " + letra + ": não apareceu.");
            return letra;
        }

        static char LetraLivre()
        {
            var usadas = new HashSet<char>(DriveInfo.GetDrives().Select(x => char.ToUpperInvariant(x.Name[0])));
            foreach (var c in "PVWXYZQRSTUONMLKJIHGFED")
                if (!usadas.Contains(c)) return c;
            throw new ErroAmigavel("Não há letra de unidade livre.");
        }

        public void RemoverParticao(int disco, int particao, char letra)
        {
            if (letra != '\0')
            {
                int c;
                Executar(Sys("mountvol.exe"), letra + ": /p", out c);   // solta a unidade mesmo com janelas abertas
            }
            Ps("Remove-Partition -DiskNumber " + disco + " -PartitionNumber " + particao + " -Confirm:$false");
        }

        public void Redimensionar(int disco, long offset, long tamanho)
        {
            Ps(@"
Update-Disk -Number {D} -ErrorAction SilentlyContinue
$p = Get-Partition -DiskNumber {D} | Where-Object { $_.Offset -eq {O} }
if (-not $p) { throw 'Partição não encontrada no disco {D}.' }
$t = {T}
if ($t -le 0) { $t = (Get-PartitionSupportedSize -DiskNumber {D} -PartitionNumber $p.PartitionNumber).SizeMax }
if ($t -ne $p.Size) { Resize-Partition -DiskNumber {D} -PartitionNumber $p.PartitionNumber -Size $t }"
                .Replace("{D}", disco.ToString()).Replace("{O}", offset.ToString()).Replace("{T}", tamanho.ToString()));
        }

        static string Arg(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        public string Bcd(string loja, params string[] args)
        {
            var l = new List<string>();
            if (!string.IsNullOrEmpty(loja)) { l.Add("/store"); l.Add(loja); }
            l.AddRange(args);
            int c;
            string saida = Executar(Sys("bcdedit.exe"), string.Join(" ", l.Select(Arg)), out c);
            if (c != 0) throw new Exception("bcdedit: " + LimparErro(saida));
            return saida;
        }

        public void ExportarBcd(string loja, string destino)
        {
            if (!string.IsNullOrEmpty(loja)) { File.Copy(loja, destino, true); return; }
            Bcd(null, "/export", destino);
        }

        public void SuspenderBitLocker(char letra)
        {
            int c;
            var s = Executar(Sys("manage-bde.exe"), "-protectors -disable " + letra + ": -RebootCount 2", out c);
            if (c != 0) throw new Exception("Não consegui pausar o BitLocker: " + LimparErro(s));
        }

        public int InjetarNoBootWim(string bootWim, string pastaArquivos)
        {
            var d = Chaves(Ps(@"
$wim = {W}
$mnt = Join-Path $env:TEMP ('xpv-wim-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $mnt | Out-Null
$imgs = @(Get-WindowsImage -ImagePath $wim)
$idx = ($imgs | Where-Object { $_.ImageName -match 'Setup' } | Select-Object -Last 1).ImageIndex
if (-not $idx) { $idx = $imgs.Count }
Set-ItemProperty -LiteralPath $wim -Name IsReadOnly -Value $false
Mount-WindowsImage -ImagePath $wim -Index $idx -Path $mnt | Out-Null
$ok = $false
try { Copy-Item -Path (Join-Path {X} '*') -Destination $mnt -Recurse -Force; $ok = $true }
finally {
  [GC]::Collect()
  $feito = $false
  for ($i = 0; $i -lt 6 -and -not $feito; $i++) {
    try {
      if ($ok) { Dismount-WindowsImage -Path $mnt -Save -ErrorAction Stop | Out-Null } else { Dismount-WindowsImage -Path $mnt -Discard -ErrorAction Stop | Out-Null }
      $feito = $true
    } catch { if ($i -eq 5) { throw } ; Start-Sleep -Seconds 3 }
  }
  Remove-Item -LiteralPath $mnt -Recurse -Force -ErrorAction SilentlyContinue
}
'INDICE=' + $idx".Replace("{W}", Q(bootWim)).Replace("{X}", Q(pastaArquivos)), 1800000));
            return (int)N(d, "INDICE");
        }

        public void CopiarArquivo(string de, string para, Action<long> progresso, CancellationToken ct)
        {
            const int BUF = 4 * 1024 * 1024;
            var buf = new byte[BUF];
            using (var i = new FileStream(de, FileMode.Open, FileAccess.Read, FileShare.Read, BUF, FileOptions.SequentialScan))
            using (var o = new FileStream(para, FileMode.Create, FileAccess.Write, FileShare.None, BUF))
            {
                try { o.SetLength(i.Length); } catch { }
                long feito = 0; int n;
                var t = Stopwatch.StartNew();
                while ((n = i.Read(buf, 0, BUF)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    o.Write(buf, 0, n);
                    feito += n;
                    if (t.ElapsedMilliseconds > 120) { progresso(feito); t.Restart(); }
                }
                progresso(feito);
            }
            try { File.SetLastWriteTime(para, File.GetLastWriteTime(de)); } catch { }
        }

        public void Esperar(int ms) { Thread.Sleep(ms); }
    }

    /// <summary>
    /// Simulação: um disco virtual de mentira, nada no PC é alterado.
    /// A ISO é aberta de verdade (só leitura) para a análise ser real.
    /// </summary>
    public class OpsSimulada : IOps
    {
        public bool Simulado { get { return true; } }
        public bool Uefi { get; set; }
        public double Velocidade = 1;            // 0 = instantâneo (testes)
        public string Estilo = "GPT";
        public bool BitLocker;
        public long Usado = 180 * Util.GB;
        public List<string> ComandosBcd = new List<string>();
        public Dictionary<string, string> EntradasBcd = new Dictionary<string, string>();
        public List<InfoParticao> Disco = new List<InfoParticao>();
        public Func<string, string> Montador;    // como montar a ISO (padrão: real)
        public Action<string> Desmontador;
        readonly Random rnd = new Random(7);

        public OpsSimulada(long tamanhoC = 475 * Util.GB, bool uefi = true)
        {
            Uefi = uefi;
            long o = Util.MB;
            Disco.Add(new InfoParticao { Numero = 1, Offset = o, Tamanho = 100 * Util.MB, Tipo = "System" }); o += 100 * Util.MB;
            Disco.Add(new InfoParticao { Numero = 2, Offset = o, Tamanho = 16 * Util.MB, Tipo = "Reserved" }); o += 16 * Util.MB;
            Disco.Add(new InfoParticao { Numero = 3, Offset = o, Tamanho = tamanhoC, Letra = 'C', Tipo = "Basic" }); o += tamanhoC;
            Disco.Add(new InfoParticao { Numero = 4, Offset = o, Tamanho = 750 * Util.MB, Tipo = "Recovery" });
        }

        void Dorme(int ms) { if (Velocidade > 0) Thread.Sleep((int)(ms * Velocidade)); }
        public void Esperar(int ms) { Dorme(ms); }

        public InfoVolume Volume(char letra)
        {
            Dorme(900);
            var p = Disco.FirstOrDefault(x => x.Letra == char.ToUpperInvariant(letra));
            if (p == null) throw new Exception("Unidade " + letra + ": não existe no disco simulado.");
            bool ehPv = p.Tipo == "PenVirtual";
            return new InfoVolume
            {
                Letra = p.Letra, Disco = 0, Particao = p.Numero, Offset = p.Offset, Tamanho = p.Tamanho,
                TamanhoMin = ehPv ? p.Tamanho : Usado + 4 * Util.GB, TamanhoMax = p.Tamanho,
                Livre = ehPv ? p.Tamanho / 3 : p.Tamanho - Usado, Estilo = Estilo, SistemaArquivos = "NTFS",
                Rotulo = ehPv ? Motor.Rotulo : "Windows", NomeDisco = "NVMe SSD simulado", Barramento = "NVMe",
                TamanhoDisco = 512 * Util.GB, EhSistema = !ehPv, QtdParticoes = Disco.Count, BitLocker = BitLocker && !ehPv,
            };
        }

        public List<InfoParticao> Particoes(int disco)
        {
            return Disco.Select(x => new InfoParticao { Numero = x.Numero, Offset = x.Offset, Tamanho = x.Tamanho, Letra = x.Letra, Tipo = x.Tipo }).ToList();
        }

        public string MontarIso(string iso, out bool montouAgora)
        {
            if (Montador != null) { montouAgora = true; return Montador(iso); }
            return new OpsReal().MontarIso(iso, out montouAgora);
        }

        public void DesmontarIso(string iso)
        {
            if (Desmontador != null) { Desmontador(iso); return; }
            if (Montador == null) new OpsReal().DesmontarIso(iso);
        }

        public List<string> RestosAtualizacao = new List<string>();
        public List<string> LimparAtualizacaoPendente() { var r = RestosAtualizacao.ToList(); RestosAtualizacao.Clear(); return r; }

        InfoParticao Achar(int numero) { var p = Disco.FirstOrDefault(x => x.Numero == numero); if (p == null) throw new Exception("Partição " + numero + " não existe."); return p; }

        public void Encolher(int disco, int particao, long novoTamanho)
        {
            Dorme(2500);
            var p = Achar(particao);
            if (novoTamanho < Usado) throw new Exception("Tamanho menor que o espaço usado.");
            p.Tamanho = novoTamanho;
        }

        public char CriarParticao(int disco, long offset, long tamanho, string rotulo, bool mbr, out int numero)
        {
            Dorme(1800);
            foreach (var x in Disco)
                if (offset < x.Fim && offset + tamanho > x.Offset) throw new Exception("Sobreposição com a partição " + x.Numero + " (simulação pegou o erro).");
            if (mbr && Disco.Count >= 4) throw new Exception("MBR cheio.");
            numero = Disco.Max(x => x.Numero) + 1;
            Disco.Add(new InfoParticao { Numero = numero, Offset = offset, Tamanho = tamanho, Letra = 'P', Tipo = "PenVirtual" });
            Disco.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            return 'P';
        }

        public void RemoverParticao(int disco, int particao, char letra)
        {
            Dorme(1200);
            Disco.Remove(Achar(particao));
        }

        public void Redimensionar(int disco, long offset, long tamanho)
        {
            Dorme(2000);
            var p = Disco.FirstOrDefault(x => x.Offset == offset);
            if (p == null) throw new Exception("Partição não encontrada no offset " + offset);
            var prox = Disco.Where(x => x.Offset > p.Offset).OrderBy(x => x.Offset).FirstOrDefault();
            long max = (prox != null ? prox.Offset : 512 * Util.GB) - p.Offset;
            long alvo = tamanho <= 0 ? max : tamanho;
            if (alvo > max) throw new Exception("Não há espaço livre colado para estender.");
            p.Tamanho = alvo;
        }

        public string Bcd(string loja, params string[] args)
        {
            Dorme(120);
            string cmd = "bcdedit " + (loja != null ? "/store " + loja + " " : "") + string.Join(" ", args);
            ComandosBcd.Add(cmd);
            if (args.Length > 0 && args[0] == "/create")
            {
                string g = "{" + Guid.NewGuid().ToString() + "}";
                EntradasBcd[g] = string.Join(" ", args);
                return "A entrada " + g + " foi criada com êxito.";
            }
            if (args.Length > 1 && args[0] == "/delete")
            {
                if (!EntradasBcd.Remove(args[1].ToLowerInvariant())) throw new Exception("O identificador especificado não existe.");
                return "A operação foi concluída com êxito.";
            }
            if (args.Length > 1 && args[0] == "/enum" && args[1] == "{bootmgr}")
                return "Gerenciador de Inicialização do Windows\n--------------------------------\nidentificador           {bootmgr}\ndevice                  partition=\\Device\\HarddiskVolume1\ndescription             Windows Boot Manager\nlocale                  pt-BR\ndefault                 {current}\ndisplayorder            {current}\ntimeout                 0\n";
            if (args.Length > 1 && args[0] == "/enum")
            {
                var sb = new StringBuilder();
                foreach (var kv in EntradasBcd) sb.Append("Entrada\n--------\nidentificador           " + kv.Key + "\ndescription             " + kv.Value + "\n\n");
                return sb.ToString();
            }
            return "A operação foi concluída com êxito.";
        }

        public void ExportarBcd(string loja, string destino)
        {
            Dorme(400);
            ComandosBcd.Add("bcdedit /export " + destino + " (simulado, nada gravado)");
        }

        public void SuspenderBitLocker(char letra) { Dorme(400); }
        public int InjetarNoBootWim(string bootWim, string pastaArquivos) { Dorme(4000); return 2; }

        public void CopiarArquivo(string de, string para, Action<long> progresso, CancellationToken ct)
        {
            long tam = 0;
            try { tam = new FileInfo(de).Length; } catch { }
            if (Velocidade <= 0) { progresso(tam); return; }
            double bps = 420.0 * Util.MB * (0.85 + rnd.NextDouble() * 0.3) / Velocidade;
            long feito = 0;
            while (feito < tam)
            {
                ct.ThrowIfCancellationRequested();
                Thread.Sleep(60);
                feito = Math.Min(tam, feito + (long)(bps * 0.06));
                progresso(feito);
            }
            progresso(tam);
        }
    }
}
