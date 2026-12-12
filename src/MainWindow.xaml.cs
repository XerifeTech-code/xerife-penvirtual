using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace PenVirtual
{
    public partial class MainWindow : Window
    {
        readonly OpsReal opsReal = new OpsReal();
        OpsSimulada opsSim;
        IOps ops;
        Motor motor;
        string isoCaminho;
        InfoIso iso;
        InfoVolume vol;
        int analiseVol;               // descarta resultados velhos
        Personalizacao pers;
        CancellationTokenSource cts;
        bool ocupado;
        InfoPenVirtual pvSimulado;
        readonly string arqPrefs = Path.Combine(Anuncios.PastaDados, "preferencias.ini");
        readonly List<string> logTecnico = new List<string>();
        readonly string[] args;

        static readonly SolidColorBrush CVerde = Cor("#00E676"), CCiano = Cor("#00D4FF"), CAmarelo = Cor("#FFB020"),
            CVermelho = Cor("#FF5370"), CApagado = Cor("#5F6B80"), CTexto = Cor("#C9D3E3");

        static SolidColorBrush Cor(string h) { var b = (SolidColorBrush)new BrushConverter().ConvertFrom(h); b.Freeze(); return b; }

        public MainWindow(string[] args)
        {
            this.args = args ?? new string[0];
            InitializeComponent();
            opsReal.Rastro = t => { lock (logTecnico) { logTecnico.Add(DateTime.Now.ToString("HH:mm:ss ") + t); } };
            ops = opsReal;
            motor = NovoMotor(ops);
            pers = Personalizacao.Carregar(arqPrefs);
            Loaded += Iniciar;
            ContentRendered += (s, a) => Dispatcher.BeginInvoke(new Action(AvisoPrimeiraVez), DispatcherPriority.ApplicationIdle);
            Closing += (s, e) =>
            {
                if (ocupado && !Confirmar("Ainda está trabalhando", "Se fechar agora, a operação é interrompida. Fechar mesmo assim?"))
                    e.Cancel = true;
                else
                {
                    try { SalvarPrefs(); } catch { }
                    if (cts != null) cts.Cancel();
                }
            };
        }

        Motor NovoMotor(IOps o)
        {
            var m = new Motor(o);
            m.Log += (t, n) => Dispatcher.BeginInvoke(new Action(() => AddLog(t, n)));
            m.Progresso += (v, t) => Dispatcher.BeginInvoke(new Action(() => Progresso(v, t)));
            m.Etapa += (i, n) => Dispatcher.BeginInvoke(new Action(() => MarcarEtapa(i, n)));
            return m;
        }

        // =====================================================================================
        //  Início
        // =====================================================================================
        void Iniciar(object sender, RoutedEventArgs e)
        {
            TxtVersao.Text = "v" + typeof(MainWindow).Assembly.GetName().Version.ToString(3);
            try { LogoImg.Source = new BitmapImage(new Uri("pack://application:,,,/logo.png")); } catch { }
            BarraTitulo.MouseLeftButtonDown += (s, a) =>
            {
                if (a.ClickCount == 2) AlternarMax();
                else { try { DragMove(); } catch { } }
            };
            BtnMin.Click += (s, a) => WindowState = WindowState.Minimized;
            BtnMax.Click += (s, a) => AlternarMax();
            BtnFechar.Click += (s, a) => Close();

            NavCriar.Checked += (s, a) => Mostrar(PagCriar);
            NavPersonalizar.Checked += (s, a) => Mostrar(PagPersonalizar);
            NavProgresso.Checked += (s, a) => Mostrar(PagProgresso);
            NavRemover.Checked += (s, a) => { Mostrar(PagRemover); AtualizarRemover(); };
            NavAjuda.Checked += (s, a) => Mostrar(PagAjuda);

            ChkSimulacao.Checked += (s, a) => TrocarModo(true);
            ChkSimulacao.Unchecked += (s, a) => TrocarModo(false);

            // ISO
            ZonaIso.MouseLeftButtonUp += (s, a) => { if (IsoCheia.Visibility != Visibility.Visible) EscolherIso(); };
            BtnTrocarIso.Click += (s, a) => EscolherIso();
            ZonaIso.DragOver += (s, a) => { a.Effects = IsoDoDrop(a) != null ? DragDropEffects.Copy : DragDropEffects.None; a.Handled = true; };
            ZonaIso.Drop += (s, a) => { var f = IsoDoDrop(a); if (f != null) CarregarIso(f); };
            Drop += (s, a) => { var f = IsoDoDrop(a); if (f != null) CarregarIso(f); };
            AllowDrop = true;

            foreach (var t in new[] { 10, 12, 16, 20 })
                CbTamanho.Items.Add(new ComboBoxItem { Content = t + " GB" + (t == 10 ? "  (recomendado)" : ""), Tag = t });
            CbTamanho.SelectedIndex = 0;
            CbTamanho.SelectionChanged += (s, a) => { AtualizarBarra(); Validar(); };
            CbUnidade.SelectionChanged += (s, a) => AnalisarUnidade();
            CarregarUnidades();

            BtnProximo.Click += (s, a) => { NavPersonalizar.IsChecked = true; };
            BtnCriarDireto.Click += (s, a) => { ChkPersonalizar.IsChecked = false; ComecarCriar(); };
            BtnVoltarCriar.Click += (s, a) => NavCriar.IsChecked = true;
            BtnCriar.Click += (s, a) => ComecarCriar();

            MontarPersonalizar();
            MontarAjuda();

            BtnCancelar.Click += (s, a) =>
            {
                if (cts != null && Confirmar("Cancelar?", "Tudo o que foi feito até agora será desfeito e o PC volta a ficar como estava."))
                { BtnCancelar.IsEnabled = false; BtnCancelar.Content = "Cancelando..."; cts.Cancel(); }
            };
            BtnErroVoltar.Click += (s, a) => { NavProgresso.Visibility = Visibility.Collapsed; NavCriar.IsChecked = true; };
            BtnDepois.Click += (s, a) => Aviso("Tudo certo!", "Quando quiser instalar, é só reiniciar e, no menu azul (30 segundos), escolher \"" + Motor.NomeBoot + "\".\n\nQuando a própria instalação reiniciar o PC, não escolha nada: ele segue sozinho para o Windows novo.\n\nLembrete: na instalação, não apague a partição " + Motor.Rotulo + ".");
            BtnReiniciar.Click += (s, a) => Reiniciar();

            BtnProcurarDeNovo.Click += (s, a) => AtualizarRemover();
            BtnRemover.Click += (s, a) => ComecarRemover();
            BtnAbrirPv.Click += (s, a) => { var pv = PvAtual(); if (pv != null && !ops.Simulado) try { Process.Start("explorer.exe", pv.Raiz); } catch { } };

            AtualizarExistente();
            Validar();

            Anuncios.AoFechar = AbrirApoio;
            IniciarAnuncios();

            // argumentos: --simulacao, --remover, ou o caminho de uma ISO
            foreach (var a in args)
            {
                if (a.Equals("--simulacao", StringComparison.OrdinalIgnoreCase)) ChkSimulacao.IsChecked = true;
                else if (a.Equals("--remover", StringComparison.OrdinalIgnoreCase) || a.Equals("--de-pendrive", StringComparison.OrdinalIgnoreCase)) NavRemover.IsChecked = true;
                else if (a.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) && File.Exists(a)) CarregarIso(a);
            }
            if (!args.Any(a => a.StartsWith("--")) && motor.Existente() != null) NavRemover.IsChecked = true;
        }

        void AlternarMax() { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }

        void Mostrar(FrameworkElement pag)
        {
            foreach (var p in new FrameworkElement[] { PagCriar, PagPersonalizar, PagProgresso, PagRemover, PagAjuda })
                p.Visibility = p == pag ? Visibility.Visible : Visibility.Collapsed;
            pag.Opacity = 0;
            pag.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            AtualizarPassos();
            if (pag == PagPersonalizar) AtualizarResumo();
        }

        void TrocarModo(bool sim)
        {
            if (ocupado) { ChkSimulacao.IsChecked = !sim; return; }
            if (sim) { opsSim = new OpsSimulada(); ops = opsSim; }
            else { ops = opsReal; pvSimulado = null; }
            motor = NovoMotor(ops);
            SeloSimulacao.Visibility = sim ? Visibility.Visible : Visibility.Collapsed;
            CarregarUnidades();
            AtualizarExistente();
            if (PagRemover.Visibility == Visibility.Visible) AtualizarRemover();
        }

        // =====================================================================================
        //  ISO
        // =====================================================================================
        static string IsoDoDrop(DragEventArgs a)
        {
            if (!a.Data.GetDataPresent(DataFormats.FileDrop)) return null;
            var f = a.Data.GetData(DataFormats.FileDrop) as string[];
            return f != null && f.Length == 1 && f[0].EndsWith(".iso", StringComparison.OrdinalIgnoreCase) ? f[0] : null;
        }

        void EscolherIso()
        {
            if (ocupado) return;
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "ISO do Windows (*.iso)|*.iso", Title = "Escolha a ISO do Windows 10 ou 11" };
            string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(dl)) d.InitialDirectory = dl;
            if (d.ShowDialog(this) == true) CarregarIso(d.FileName);
        }

        async void CarregarIso(string caminho)
        {
            if (ocupado) return;
            NavCriar.IsChecked = true;
            isoCaminho = caminho;
            iso = null;
            IsoVazia.Visibility = Visibility.Collapsed;
            IsoCheia.Visibility = Visibility.Collapsed;
            IsoCarregando.Visibility = Visibility.Visible;
            GiroIso.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
            Validar();
            var m = motor;
            InfoIso r = await Task.Run(() => m.AnalisarIso(caminho));
            if (isoCaminho != caminho) return;
            iso = r;
            GiroIso.BeginAnimation(RotateTransform.AngleProperty, null);
            IsoCarregando.Visibility = Visibility.Collapsed;
            IsoCheia.Visibility = Visibility.Visible;
            IsoArquivo.Text = Path.GetFileName(caminho);
            IsoChips.Children.Clear();
            if (r.Valida)
            {
                IsoTitulo.Text = (r.Nome + " " + r.Versao).Trim();
                IsoIcone.Text = "";
                IsoIcone.Foreground = CVerde;
                Chip(IsoChips, "", "ISO válida", CVerde);
                Chip(IsoChips, "", r.Arquitetura, CCiano);
                Chip(IsoChips, "", Util.Tam(r.Bytes), CCiano);
                Chip(IsoChips, "", r.Arquivos + " arquivos", CCiano);
                if (r.Build > 0) Chip(IsoChips, "", "build " + r.Build, CCiano);
                if (!string.IsNullOrEmpty(r.Idioma)) Chip(IsoChips, "", r.Idioma, CCiano);
                Chip(IsoChips, "", r.ArquivoInstalacao, CCiano);
                IsoProblema.Visibility = Visibility.Collapsed;
            }
            else
            {
                IsoTitulo.Text = "ISO não serve";
                IsoIcone.Text = "";
                IsoIcone.Foreground = CVermelho;
                IsoProblema.Text = string.Join("\n", r.Problemas);
                IsoProblema.Visibility = Visibility.Visible;
            }
            Validar();
            AtualizarBarra();
        }

        static void Chip(Panel p, string icone, string texto, Brush cor)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = icone, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, Foreground = cor, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = texto, FontSize = 12, Foreground = Cor("#DCE4F0") });
            p.Children.Add(new Border { Child = sp, CornerRadius = new CornerRadius(8), Background = Cor("#1A2336"), Padding = new Thickness(9, 5, 10, 5), Margin = new Thickness(0, 0, 6, 6) });
        }

        // =====================================================================================
        //  Unidade
        // =====================================================================================
        void CarregarUnidades()
        {
            CbUnidade.Items.Clear();
            if (ops.Simulado)
            {
                var v = opsSim.Disco.First(x => x.Letra == 'C');
                CbUnidade.Items.Add(new ComboBoxItem { Content = "C:  Windows (disco simulado) • " + Util.Tam(v.Tamanho), Tag = 'C' });
            }
            else
            {
                string sistema = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                foreach (var d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        if (!d.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase)) continue;
                        if (d.VolumeLabel.Equals(Motor.Rotulo, StringComparison.OrdinalIgnoreCase)) continue;
                        bool ehSis = d.Name.Equals(sistema, StringComparison.OrdinalIgnoreCase);
                        string nome = string.IsNullOrEmpty(d.VolumeLabel) ? (ehSis ? "Windows" : "Disco local") : d.VolumeLabel;
                        var it = new ComboBoxItem { Content = d.Name.TrimEnd('\\') + "  " + nome + " • " + Util.Tam(d.AvailableFreeSpace) + " livres", Tag = d.Name[0] };
                        if (ehSis) CbUnidade.Items.Insert(0, it); else CbUnidade.Items.Add(it);
                    }
                    catch { }
                }
            }
            if (CbUnidade.Items.Count > 0) CbUnidade.SelectedIndex = 0;
            else { TxtDiscoStatus.Text = "Nenhuma unidade NTFS encontrada."; vol = null; Validar(); }
        }

        async void AnalisarUnidade()
        {
            var it = CbUnidade.SelectedItem as ComboBoxItem;
            if (it == null) return;
            char l = (char)it.Tag;
            int n = ++analiseVol;
            vol = null;
            DiscoChips.Children.Clear();
            TxtDiscoStatus.Text = "Analisando a unidade " + l + ": (o Windows calcula quanto dá para diminuir)...";
            TxtDiscoStatus.Foreground = CTexto;
            Validar();
            var o = ops;
            try
            {
                var v = await Task.Run(() => o.Volume(l));
                if (n != analiseVol || o != ops) return;
                vol = v;
                TxtDiscoNome.Text = ("DISCO " + v.Disco + " • " + v.NomeDisco + " • " + v.Estilo + " • " + Util.Tam(v.TamanhoDisco)).ToUpperInvariant();
                Chip(DiscoChips, "", ops.Uefi ? "UEFI" : "BIOS (Legacy)", CCiano);
                Chip(DiscoChips, "", v.Estilo, CCiano);
                if (!string.IsNullOrEmpty(v.Barramento)) Chip(DiscoChips, "", v.Barramento, CCiano);
                Chip(DiscoChips, v.BitLocker ? "" : "", v.BitLocker ? "BitLocker ligado" : "Sem BitLocker", v.BitLocker ? CAmarelo : CVerde);
                Chip(DiscoChips, "", "Pode diminuir até " + Util.Tam(Math.Max(0, v.Tamanho - v.TamanhoMin)), CVerde);
                TxtDiscoStatus.Text = "";
            }
            catch (Exception ex)
            {
                if (n != analiseVol) return;
                TxtDiscoStatus.Text = "Não consegui ler a unidade: " + ex.Message;
                TxtDiscoStatus.Foreground = CVermelho;
            }
            AtualizarBarra();
            Validar();
        }

        int TamanhoGB { get { var it = CbTamanho.SelectedItem as ComboBoxItem; return it == null ? 10 : (int)it.Tag; } }

        void AtualizarBarra()
        {
            if (vol == null)
            {
                ColUsado.Width = new GridLength(6, GridUnitType.Star); ColLivre.Width = new GridLength(3, GridUnitType.Star); ColPen.Width = new GridLength(1, GridUnitType.Star);
                LegUsado.Text = "Usado"; LegLivre.Text = "Livre"; LegPen.Text = "Pendrive virtual: " + TamanhoGB + " GB";
                return;
            }
            long pen = iso != null && iso.Valida ? motor.TamanhoNecessario(iso, TamanhoGB) : TamanhoGB * Util.GB;
            long usado = vol.Tamanho - vol.Livre;
            long livre = Math.Max(0, vol.Livre - pen);
            double t = Math.Max(1, vol.Tamanho);
            ColUsado.Width = new GridLength(Math.Max(0.02, usado / t), GridUnitType.Star);
            ColLivre.Width = new GridLength(Math.Max(0.0, livre / t), GridUnitType.Star);
            ColPen.Width = new GridLength(Math.Max(0.06, pen / t), GridUnitType.Star);
            LegUsado.Text = "Usado " + Util.Tam(usado);
            LegLivre.Text = "Livre depois " + Util.Tam(livre);
            LegPen.Text = "Pendrive virtual " + Util.Tam(pen);
        }

        List<string> avisosAtuais = new List<string>();
        long tamanhoPlanejado;

        bool Validar()
        {
            bool ok = false;
            avisosAtuais = new List<string>();
            if (isoCaminho == null) { TxtAvisoCriar.Text = "Escolha a ISO do Windows para começar."; TxtAvisoCriar.Foreground = CApagado; }
            else if (iso == null) { TxtAvisoCriar.Text = "Abrindo a ISO..."; TxtAvisoCriar.Foreground = CApagado; }
            else if (vol == null) { TxtAvisoCriar.Text = "Analisando a unidade..."; TxtAvisoCriar.Foreground = CApagado; }
            else
            {
                try
                {
                    var o = new Opcoes { TamanhoGB = TamanhoGB, Unidade = vol.Letra };
                    avisosAtuais = motor.Validar(o, iso, vol, out tamanhoPlanejado);
                    ok = true;
                    TxtAvisoCriar.Text = avisosAtuais.Count > 0 ? "⚠ " + string.Join("  ", avisosAtuais) : "✓ Tudo pronto. Vamos usar " + Util.Tam(tamanhoPlanejado) + " de " + vol.Letra + ":.";
                    TxtAvisoCriar.Foreground = avisosAtuais.Count > 0 ? CAmarelo : CVerde;
                }
                catch (ErroAmigavel ex) { TxtAvisoCriar.Text = ex.Message; TxtAvisoCriar.Foreground = CVermelho; }
            }
            BtnProximo.IsEnabled = ok && !ocupado;
            BtnCriarDireto.IsEnabled = ok && !ocupado;
            BtnCriar.IsEnabled = ok && !ocupado;
            AtualizarPassos();
            return ok;
        }

        void AtualizarPassos()
        {
            int ativo = PagProgresso.Visibility == Visibility.Visible ? (CartaoFim.Visibility == Visibility.Visible ? 4 : 3)
                      : PagPersonalizar.Visibility == Visibility.Visible ? 2 : 1;
            var passos = new[] { Passo1, Passo2, Passo3, Passo4 };
            for (int i = 0; i < 4; i++)
            {
                passos[i].Background = Cor(i + 1 == ativo ? "#0E2C21" : (i + 1 < ativo ? "#10201A" : "#141B29"));
                passos[i].BorderBrush = Cor(i + 1 == ativo ? "#00E676" : (i + 1 < ativo ? "#1F6B48" : "#22304A"));
            }
        }

        // =====================================================================================
        //  Personalizar
        // =====================================================================================
        readonly List<CheckBox> chkOtim = new List<CheckBox>(), chkProg = new List<CheckBox>();
        readonly List<RadioButton> rbPreset = new List<RadioButton>();
        bool aplicandoPreset, sincronizandoPreset;

        void MontarPresets()
        {
            foreach (var pr in Presets.Todos)
            {
                var sp = new StackPanel();
                var linha = new StackPanel { Orientation = Orientation.Horizontal };
                linha.Children.Add(new TextBlock { Text = pr.Icone, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14, Foreground = CCiano, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
                linha.Children.Add(new TextBlock { Text = pr.Nome, FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
                sp.Children.Add(linha);
                sp.Children.Add(new TextBlock { Text = pr.Otimizacoes.Count + " ajustes • " + pr.Programas.Count + " programas", FontSize = 10.5, Foreground = CApagado, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
                var rb = new RadioButton { Style = (Style)FindResource("Preset"), Content = sp, Tag = pr, ToolTip = pr.Descricao };
                AutomationProperties.SetAutomationId(rb, "Preset_" + pr.Id);
                rb.Checked += (s, a) => { if (!sincronizandoPreset) AplicarPreset((Preset)((RadioButton)s).Tag); };
                rbPreset.Add(rb); GradePresets.Children.Add(rb);
            }
        }

        void AplicarPreset(Preset pr)
        {
            LerPersonalizacao();
            pr.Aplicar(pers);
            aplicandoPreset = true;
            try
            {
                ChkPersonalizar.IsChecked = true;
                ChkRequisitos.IsChecked = ChkSemInternet.IsChecked = ChkPrivacidade.IsChecked = ChkAutoLogin.IsChecked = true;
                ChkInstalarSozinho.IsChecked = pr.InstalarSozinho;
                foreach (var c in chkOtim) c.IsChecked = pr.Otimizacoes.Contains((string)c.Tag);
                foreach (var c in chkProg) c.IsChecked = pr.Programas.Contains((string)c.Tag);
            }
            finally { aplicandoPreset = false; }
            AtualizarResumo();
        }

        void MontarPersonalizar()
        {
            AbaInstalacao.Checked += (s, a) => AbaPers(PainelInstalacao);
            AbaOtimizacoes.Checked += (s, a) => AbaPers(PainelOtimizacoes);
            AbaProgramas.Checked += (s, a) => AbaPers(PainelProgramas);

            CbEdicao.Items.Add(new ComboBoxItem { Content = "Perguntar na instalação", Tag = "" });
            CbEdicao.Items.Add(new ComboBoxItem { Content = "Windows Pro", Tag = "Pro" });
            CbEdicao.Items.Add(new ComboBoxItem { Content = "Windows Home", Tag = "Home" });
            CbEdicao.SelectedIndex = pers.Edicao == "Pro" ? 1 : pers.Edicao == "Home" ? 2 : 0;

            ChkPersonalizar.IsChecked = pers.Ativa;
            TxtUsuario.Text = pers.Usuario;
            TxtNomePc.Text = pers.NomePc;
            ChkRequisitos.IsChecked = pers.PularRequisitos;
            ChkSemInternet.IsChecked = pers.SemInternet;
            ChkPrivacidade.IsChecked = pers.PularPrivacidade;
            ChkAutoLogin.IsChecked = pers.LoginAutomatico;
            ChkInstalarSozinho.IsChecked = pers.InstalarProgramasSozinho;

            MontarPresets();
            foreach (var o in Catalogo.Otimizacoes)
            {
                var c = Marcador(o.Nome, o.Descricao, o.Grupo, null);
                c.Tag = o.Id; c.IsChecked = pers.Otimizacoes.Contains(o.Id);
                chkOtim.Add(c); GradeOtimizacoes.Children.Add(c);
            }
            foreach (var p in Catalogo.Programas)
            {
                var c = Marcador(p.Nome, p.Descricao, null, p.Nome.Substring(0, 1));
                c.Tag = p.Id; c.IsChecked = pers.Programas.Contains(p.Id);
                chkProg.Add(c); GradeProgramas.Children.Add(c);
            }
            BtnOtimRecomendadas.Click += (s, a) => { foreach (var c in chkOtim) c.IsChecked = Catalogo.Otimizacoes.First(o => o.Id == (string)c.Tag).Padrao; };
            BtnOtimNenhuma.Click += (s, a) => { foreach (var c in chkOtim) c.IsChecked = false; };
            BtnProgBasicos.Click += (s, a) => { foreach (var c in chkProg) c.IsChecked = Catalogo.Programas.First(o => o.Id == (string)c.Tag).Padrao; };
            BtnProgNenhum.Click += (s, a) => { foreach (var c in chkProg) c.IsChecked = false; };

            RoutedEventHandler mudou = (s, a) => { if (!aplicandoPreset) AtualizarResumo(); };
            foreach (var c in chkOtim.Concat(chkProg).Concat(new[] { ChkPersonalizar, ChkRequisitos, ChkSemInternet, ChkPrivacidade, ChkAutoLogin, ChkInstalarSozinho }))
            { c.Checked += mudou; c.Unchecked += mudou; }
            TxtUsuario.TextChanged += (s, a) => AtualizarResumo();
            TxtNomePc.TextChanged += (s, a) => AtualizarResumo();
            CbEdicao.SelectionChanged += (s, a) => AtualizarResumo();
            AtualizarResumo();
        }

        void AbaPers(FrameworkElement p)
        {
            foreach (var x in new FrameworkElement[] { PainelInstalacao, PainelOtimizacoes, PainelProgramas })
                x.Visibility = x == p ? Visibility.Visible : Visibility.Collapsed;
        }

        CheckBox Marcador(string nome, string desc, string grupo, string inicial)
        {
            var sp = new StackPanel();
            var linha = new DockPanel();
            if (inicial != null)
            {
                var bola = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(7), Background = Cor("#1A2B44"), Margin = new Thickness(0, 0, 9, 0) };
                bola.Child = new TextBlock { Text = inicial, FontWeight = FontWeights.Bold, Foreground = CCiano, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(bola, Dock.Left);
                linha.Children.Add(bola);
            }
            if (grupo != null)
            {
                var g = new TextBlock { Text = grupo.ToUpperInvariant(), FontSize = 9, FontWeight = FontWeights.Bold, Foreground = CApagado, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                DockPanel.SetDock(g, Dock.Right);
                linha.Children.Add(g);
            }
            var tsp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            tsp.Children.Add(new TextBlock { Text = nome, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (inicial != null) tsp.Children.Add(new TextBlock { Text = desc, FontSize = 11, Foreground = Cor("#8A97AD"), TextTrimming = TextTrimming.CharacterEllipsis });
            linha.Children.Add(tsp);
            sp.Children.Add(linha);
            if (inicial == null) sp.Children.Add(new TextBlock { Text = desc, FontSize = 12, Foreground = Cor("#8A97AD"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            return new CheckBox { Style = (Style)FindResource("Marca"), Content = sp, ToolTip = desc };
        }

        void LerPersonalizacao()
        {
            pers.Ativa = ChkPersonalizar.IsChecked == true;
            pers.Usuario = TxtUsuario.Text.Trim();
            pers.Senha = TxtSenha.Password;
            pers.NomePc = TxtNomePc.Text.Trim();
            pers.Edicao = (string)((ComboBoxItem)CbEdicao.SelectedItem).Tag;
            pers.PularRequisitos = ChkRequisitos.IsChecked == true;
            pers.SemInternet = ChkSemInternet.IsChecked == true;
            pers.PularPrivacidade = ChkPrivacidade.IsChecked == true;
            pers.LoginAutomatico = ChkAutoLogin.IsChecked == true;
            pers.InstalarProgramasSozinho = ChkInstalarSozinho.IsChecked == true;
            pers.Otimizacoes = new HashSet<string>(chkOtim.Where(c => c.IsChecked == true).Select(c => (string)c.Tag));
            pers.Programas = new HashSet<string>(chkProg.Where(c => c.IsChecked == true).Select(c => (string)c.Tag));
        }

        void SalvarPrefs() { LerPersonalizacao(); pers.Salvar(arqPrefs); }

        void AtualizarResumo()
        {
            if (TxtResumo == null || CbEdicao.SelectedItem == null) return;
            LerPersonalizacao();
            var atual = Presets.Detectar(pers);
            sincronizandoPreset = true;
            try { foreach (var rb in rbPreset) rb.IsChecked = rb.Tag == atual; }
            finally { sincronizandoPreset = false; }
            TxtPresetAtual.Text = !pers.Ativa ? "" : atual != null ? "Usando: " + atual.Nome : "Personalizado";
            CapaDesligada.Visibility = pers.Ativa ? Visibility.Collapsed : Visibility.Visible;
            string erro = pers.Validar();
            TxtErroConta.Text = erro ?? "";
            if (!pers.Ativa) { TxtResumo.Text = "Instalação padrão (sem personalização)"; TxtResumo2.Text = "O instalador do Windows faz as perguntas de sempre."; return; }
            TxtResumo.Text = "Conta \"" + (pers.Usuario.Length > 0 ? pers.Usuario : "?") + "\" • " + pers.Otimizacoes.Count + " otimizações • " + pers.Programas.Count + " programas";
            var partes = new List<string>();
            if (pers.PularRequisitos) partes.Add("sem requisitos de TPM/CPU");
            if (pers.SemInternet) partes.Add("sem exigir internet");
            if (pers.PularPrivacidade) partes.Add("pula privacidade");
            partes.Add(pers.Edicao == "" ? "edição: perguntar" : "Windows " + pers.Edicao);
            TxtResumo2.Text = string.Join(" • ", partes);
        }

        // =====================================================================================
        //  Criar
        // =====================================================================================
        void ComecarCriar()
        {
            if (ocupado) return;
            if (!Validar()) { NavCriar.IsChecked = true; return; }
            LerPersonalizacao();
            string erro = pers.Validar();
            if (erro != null)
            {
                NavPersonalizar.IsChecked = true; AbaInstalacao.IsChecked = true;
                TxtErroConta.Text = erro;
                return;
            }
            SalvarPrefs();
            var itens = new List<string>
            {
                "Diminuir a unidade " + vol.Letra + ": em " + Util.Tam(tamanhoPlanejado) + " (seus arquivos não são tocados)",
                "Criar a partição " + Motor.Rotulo + " e copiar a ISO (" + Util.Tam(iso.Bytes) + ")",
                pers.Ativa ? "Gravar o arquivo de resposta com suas escolhas" : "Instalação padrão, sem arquivo de resposta",
                "Criar a entrada \"" + Motor.NomeBoot + "\" no menu de boot",
            };
            var corpo = new StackPanel();
            foreach (var t in itens)
            {
                var l = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
                var ic = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), Foreground = CVerde, Margin = new Thickness(0, 2, 10, 0) };
                DockPanel.SetDock(ic, Dock.Left);
                l.Children.Add(ic);
                l.Children.Add(new TextBlock { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = CTexto });
                corpo.Children.Add(l);
            }
            foreach (var a in avisosAtuais)
                corpo.Children.Add(new TextBlock { Text = "⚠ " + a, TextWrapping = TextWrapping.Wrap, Foreground = CAmarelo, Margin = new Thickness(0, 4, 0, 0) });
            corpo.Children.Add(new TextBlock
            {
                Text = ops.Simulado ? "Modo simulação: nada será alterado no seu PC." : "Use por sua conta e risco. Se algo der errado no meio, a ferramenta desfaz o que fez, mas reinstalar o Windows apaga o sistema antigo: tenha backup e, se puder, teste antes numa máquina virtual ou num PC secundário.",
                TextWrapping = TextWrapping.Wrap, Foreground = ops.Simulado ? CAmarelo : Cor("#8A97AD"), Margin = new Thickness(0, 10, 0, 0), FontSize = 12,
            });
            AbrirModal(ops.Simulado ? "Simular a criação do pendrive virtual?" : "Criar o pendrive virtual agora?", corpo,
                new Tuple<string, bool, Action>("Cancelar", false, null),
                new Tuple<string, bool, Action>(ops.Simulado ? "Simular agora" : "Criar agora", true, IniciarCriacao));
        }

        void IniciarCriacao()
        {
            ocupado = true;
            Validar();
            ChkSimulacao.IsEnabled = false;
            NavProgresso.Visibility = Visibility.Visible;
            NavProgresso.IsChecked = true;
            NavRemover.IsEnabled = false;
            TxtProgTitulo.Text = ops.Simulado ? "Simulando a criação do pendrive virtual..." : "Criando o pendrive virtual...";
            TxtProgSub.Text = ops.Simulado ? "Simulação: nenhum disco é alterado." : "Pode usar o PC normalmente. Não desligue até terminar.";
            CartaoFim.Visibility = Visibility.Collapsed;
            CartaoErro.Visibility = Visibility.Collapsed;
            BtnCancelar.Visibility = Visibility.Visible; BtnCancelar.IsEnabled = true; BtnCancelar.Content = "Cancelar e desfazer";
            ListaLog.Items.Clear();
            MontarEtapas(ListaEtapas, Motor.NomesEtapas);
            Progresso(0, "Preparando...");
            var o = new Opcoes
            {
                Iso = isoCaminho, Unidade = vol.Letra, TamanhoGB = TamanhoGB,
                Personalizacao = pers.Ativa ? pers : null,
            };
            cts = new CancellationTokenSource();
            var m = motor; var tok = cts.Token;
            AddLog(ops.Simulado ? "MODO SIMULAÇÃO: disco virtual de 512 GB, nada é gravado." : "Xerife PenVirtual " + TxtVersao.Text + " • " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"), Nivel.Info);
            Task.Run(() => m.Criar(o, tok)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() => FimCriacao(t, m))));
        }

        void FimCriacao(Task t, Motor m)
        {
            ocupado = false;
            ChkSimulacao.IsEnabled = true;
            NavRemover.IsEnabled = true;
            BtnCancelar.Visibility = Visibility.Collapsed;
            cts = null;
            SalvarLogTecnico();
            if (t.IsFaulted || t.IsCanceled)
            {
                var ex = t.Exception != null ? t.Exception.GetBaseException() : null;
                bool cancel = t.IsCanceled || ex is OperationCanceledException;
                TxtProgTitulo.Text = cancel ? "Cancelado" : "Não deu certo";
                TxtProgSub.Text = "Tudo foi desfeito: o PC ficou como estava.";
                TxtErroTitulo.Text = cancel ? "Operação cancelada" : "Não deu certo";
                TxtErroTexto.Text = cancel ? "Nada foi alterado no seu PC." : (ex != null ? ex.Message : "Erro desconhecido.") + "\nTudo foi desfeito. O registro técnico está em " + ArquivoLog;
                CartaoErro.Visibility = Visibility.Visible;
                Validar();
                return;
            }
            string letra = m.LetraCriada ?? "?";
            TxtProgTitulo.Text = ops.Simulado ? "Simulação concluída com sucesso!" : "Pendrive virtual pronto!";
            TxtProgSub.Text = ops.Simulado ? "Todas as etapas passaram. No modo real, o PC estaria pronto para instalar." : "Agora é só reiniciar e escolher \"" + Motor.NomeBoot + "\".";
            TxtFimTitulo.Text = ops.Simulado ? "Simulação OK (nada foi alterado)" : "Pendrive virtual " + letra + ": pronto!";
            TxtFimTexto.Text = "Ao reiniciar, escolha \"" + Motor.NomeBoot + "\" no menu azul. Quando a instalação reiniciar o PC, não escolha nada: ele segue sozinho para o Windows novo. Na instalação, NÃO apague a partição " + Motor.Rotulo + "."
                + (pers.Ativa && !ops.Simulado ? " A conta \"" + pers.Usuario + "\" e suas escolhas serão aplicadas sozinhas." : "");
            CartaoFim.Visibility = Visibility.Visible;
            if (ops.Simulado)
            {
                pvSimulado = new InfoPenVirtual { Letra = letra[0], Raiz = letra + @":\", Estado = m.UltimoEstado ?? new Dictionary<string, string>(), Tamanho = tamanhoPlanejado };
                pvSimulado.Descricao = letra + ": • " + Util.Tam(tamanhoPlanejado) + " • " + (iso.Nome + " " + iso.Versao).Trim() + " (simulado)";
            }
            AtualizarExistente();
            AtualizarPassos();
            Validar();
        }

        string ArquivoLog { get { return Path.Combine(Anuncios.PastaDados, "registro-tecnico.log"); } }

        void SalvarLogTecnico()
        {
            try
            {
                Directory.CreateDirectory(Anuncios.PastaDados);
                var linhas = ListaLog.Items.OfType<TextBlock>().Select(x => x.Text).ToList();
                linhas.Add("---- comandos ----");
                lock (logTecnico) linhas.AddRange(logTecnico);
                File.AppendAllLines(ArquivoLog, new[] { "==== " + DateTime.Now }.Concat(linhas));
            }
            catch { }
        }

        void Reiniciar()
        {
            if (ops.Simulado)
            {
                Aviso("Simulação", "No modo real, o PC reiniciaria agora e mostraria o menu azul com \"" + Motor.NomeBoot + "\" (quando a instalação reiniciar, o PC segue sozinho para o Windows novo).");
                return;
            }
            if (!Confirmar("Reiniciar agora?", "Salve o que estiver aberto. O PC vai reiniciar. No menu azul, escolha \"" + Motor.NomeBoot + "\" (você tem 30 segundos).\n\nLembrete: não apague a partição " + Motor.Rotulo + " na instalação.")) return;
            try
            {
                if (!string.IsNullOrEmpty(motor.GuidSistema)) motor.BootProximaVez(null, motor.GuidSistema);
                Process.Start(new ProcessStartInfo(OpsReal.Sys("shutdown.exe"), "/r /t 3 /c \"Xerife PenVirtual: reiniciando para instalar o Windows\"") { UseShellExecute = false, CreateNoWindow = true });
            }
            catch (Exception ex) { Aviso("Não consegui reiniciar", ex.Message + "\nReinicie pelo menu Iniciar e escolha \"" + Motor.NomeBoot + "\"."); }
        }

        // ---- progresso / etapas / log
        void MontarEtapas(ItemsControl lista, string[] nomes)
        {
            lista.Items.Clear();
            for (int i = 0; i < nomes.Length; i++)
            {
                var g = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var ic = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14, Foreground = CApagado, Width = 26, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.27, 0.5) };
                DockPanel.SetDock(ic, Dock.Left);
                g.Children.Add(ic);
                g.Children.Add(new TextBlock { Text = nomes[i], Foreground = CApagado, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
                lista.Items.Add(g);
            }
        }

        void MarcarEtapa(int i, Nivel n) { MarcarEtapaEm(PagRemover.Visibility == Visibility.Visible ? ListaEtapasRemover : ListaEtapas, i, n); }

        void MarcarEtapaEm(ItemsControl lista, int i, Nivel n)
        {
            if (i < 0 || i >= lista.Items.Count) return;
            var g = (DockPanel)lista.Items[i];
            var ic = (TextBlock)g.Children[0];
            var tx = (TextBlock)g.Children[1];
            ic.RenderTransform = null;
            switch (n)
            {
                case Nivel.Passo:
                    ic.Text = ""; ic.Foreground = CCiano; tx.Foreground = Brushes.White; tx.FontWeight = FontWeights.SemiBold;
                    var rt = new RotateTransform(); ic.RenderTransform = rt;
                    rt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever });
                    break;
                case Nivel.Ok: ic.Text = ""; ic.Foreground = CVerde; tx.Foreground = CTexto; tx.FontWeight = FontWeights.Normal; break;
                case Nivel.Aviso: ic.Text = ""; ic.Foreground = CAmarelo; tx.Foreground = CTexto; tx.FontWeight = FontWeights.Normal; break;
                case Nivel.Erro: ic.Text = ""; ic.Foreground = CVermelho; tx.Foreground = CVermelho; tx.FontWeight = FontWeights.SemiBold; break;
            }
        }

        void Progresso(double v, string t)
        {
            if (PagRemover.Visibility == Visibility.Visible && ocupado)
            {
                BarraRemover.Value = v * 1000; TxtRemDetalhe.Text = t; TxtRemPorcento.Text = (int)(v * 100) + "%";
                return;
            }
            BarraProgresso.Value = v * 1000;
            TxtPorcento.Text = (int)Math.Round(v * 100) + "%";
            TxtProgDetalhe.Text = t;
        }

        void AddLog(string t, Nivel n)
        {
            var cor = n == Nivel.Ok ? CVerde : n == Nivel.Aviso ? CAmarelo : n == Nivel.Erro ? CVermelho : n == Nivel.Passo ? CCiano : Cor("#8A97AD");
            var tb = new TextBlock { Text = DateTime.Now.ToString("HH:mm:ss") + "  " + t, Foreground = cor, TextWrapping = TextWrapping.Wrap };
            ListaLog.Items.Add(tb);
            ListaLog.ScrollIntoView(tb);
            if (PagRemover.Visibility == Visibility.Visible && (n == Nivel.Ok || n == Nivel.Aviso || n == Nivel.Erro)) { TxtRemFim.Text = t; TxtRemFim.Foreground = cor; }
        }

        // =====================================================================================
        //  Remover
        // =====================================================================================
        InfoPenVirtual PvAtual() { return ops.Simulado ? pvSimulado : motor.Existente(); }

        void AtualizarExistente()
        {
            var pv = PvAtual();
            CartaoExistente.Visibility = pv != null ? Visibility.Visible : Visibility.Collapsed;
            if (pv != null) TxtExistenteLateral.Text = pv.Descricao;
        }

        void AtualizarRemover()
        {
            if (ocupado) return;
            var pv = PvAtual();
            CartaoNaoAchou.Visibility = pv == null ? Visibility.Visible : Visibility.Collapsed;
            CartaoAchou.Visibility = pv == null ? Visibility.Collapsed : Visibility.Visible;
            if (pv == null) return;
            CartaoRemovendo.Visibility = Visibility.Collapsed;
            BtnRemover.IsEnabled = true;
            TxtPvTitulo.Text = "Pendrive virtual " + pv.Letra + ":" + (ops.Simulado ? " (simulado)" : "");
            string d, w, o;
            pv.Estado.TryGetValue("data", out d); pv.Estado.TryGetValue("windows", out w); pv.Estado.TryGetValue("unidadeOrigem", out o);
            TxtPvInfo.Text = Util.Tam(pv.Tamanho) + (string.IsNullOrEmpty(w) ? "" : " • " + w) + (string.IsNullOrEmpty(d) ? "" : " • criado em " + d)
                           + "\nO espaço volta para " + (string.IsNullOrEmpty(o) ? "a unidade que fica antes dele no disco" : o + ":") + ".";
        }

        void ComecarRemover()
        {
            var pv = PvAtual();
            if (pv == null || ocupado) return;
            if (!Confirmar(ops.Simulado ? "Simular a remoção?" : "Remover o pendrive virtual?",
                "A partição " + pv.Letra + ": (" + Motor.Rotulo + ") será excluída, a entrada \"" + Motor.NomeBoot + "\" sai do boot e o espaço volta para o disco principal." +
                (ops.Simulado ? "\n\nModo simulação: nada será alterado." : ""))) return;
            ocupado = true;
            ChkSimulacao.IsEnabled = false; NavCriar.IsEnabled = false; NavPersonalizar.IsEnabled = false;
            BtnRemover.IsEnabled = false;
            CartaoRemovendo.Visibility = Visibility.Visible;
            TxtRemFim.Text = "";
            MontarEtapas(ListaEtapasRemover, Motor.NomesEtapasRemover);
            var m = motor;
            Task.Run(() => m.Remover(pv, null)).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                ocupado = false;
                ChkSimulacao.IsEnabled = true; NavCriar.IsEnabled = true; NavPersonalizar.IsEnabled = true;
                SalvarLogTecnico();
                if (t.IsFaulted)
                {
                    TxtRemFim.Text = "Não deu certo: " + t.Exception.GetBaseException().Message;
                    TxtRemFim.Foreground = CVermelho;
                    BtnRemover.IsEnabled = true;
                    return;
                }
                if (ops.Simulado) pvSimulado = null;
                TxtRemFim.Text = ops.Simulado ? "Simulação concluída: partição removida e espaço devolvido (nada foi alterado de verdade)." : "Pronto! O pendrive virtual foi removido e o espaço voltou para o disco.";
                TxtRemFim.Foreground = CVerde;
                CartaoAchou.Visibility = Visibility.Collapsed;
                AtualizarExistente();
                CarregarUnidades();
            })));
        }

        // =====================================================================================
        //  Ajuda
        // =====================================================================================
        void MontarAjuda()
        {
            var passos = new[]
            {
                new[] { "", "1. Escolha a ISO", "Baixe a ISO oficial do Windows 10 ou 11 no site da Microsoft e arraste para a ferramenta." },
                new[] { "", "2. Ela diminui o disco", "A ferramenta tira 10 GB do C: (sem apagar nada) e cria a partição " + Motor.Rotulo + "." },
                new[] { "", "3. Copia a ISO", "Os arquivos de instalação vão para essa partição, como se fosse um pendrive. Uma cópia da ferramenta vai junto." },
                new[] { "", "4. Entrada no boot", "Ao reiniciar, aparece um menu azul: escolha \"" + Motor.NomeBoot + "\". Depois o PC segue sozinho para o Windows novo." },
                new[] { "", "5. Do seu jeito", "Na aba Personalizar: conta local, sem TPM, sem internet, otimizações e programas pelo winget." },
                new[] { "", "6. Depois, remova", "Com o Windows novo pronto, abra " + Motor.PastaFerramenta + "\\XerifePenVirtual.exe no pendrive virtual e clique em Remover: o espaço volta para o C:." },
            };
            foreach (var p in passos)
            {
                var sp = new StackPanel();
                var top = new StackPanel { Orientation = Orientation.Horizontal };
                top.Children.Add(new TextBlock { Text = p[0], FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 18, Foreground = CVerde, Margin = new Thickness(0, 0, 10, 0) });
                top.Children.Add(new TextBlock { Text = p[1], FontSize = 15, FontWeight = FontWeights.SemiBold });
                sp.Children.Add(top);
                sp.Children.Add(new TextBlock { Text = p[2], TextWrapping = TextWrapping.Wrap, Foreground = Cor("#8A97AD"), Margin = new Thickness(0, 6, 0, 0) });
                GradeAjuda.Children.Add(new Border { Style = (Style)FindResource("CartaoB"), Child = sp, Margin = new Thickness(0, 0, 8, 8) });
            }
            // apoio (discreto)
            var ap = new StackPanel { Margin = new Thickness(0, 18, 8, 0) };
            ap.Children.Add(new TextBlock
            {
                Text = "O Xerife PenVirtual é totalmente gratuito. Os anúncios são dos patrocinadores; se quiser tirá-los, existe uma chave de apoio opcional.",
                TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = CApagado,
            });
            var linha = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var b1 = new Button { Content = "Tenho uma chave de apoio", Style = (Style)FindResource("BtnLink"), FontSize = 12, Margin = new Thickness(0, 0, 16, 0) };
            b1.Click += (s, a) => ModalChave();
            var b2 = new Button { Content = "Quero apoiar (tirar anúncios)", Style = (Style)FindResource("BtnLink"), FontSize = 12 };
            b2.Click += (s, a) => AbrirApoio();
            linha.Children.Add(b1); linha.Children.Add(b2);
            ap.Children.Add(linha);
            TxtChaveAtual = new TextBlock { FontSize = 12, Foreground = CVerde, Margin = new Thickness(0, 6, 0, 0) };
            ap.Children.Add(TxtChaveAtual);
            ((StackPanel)PagAjuda.Content).Children.Add(ap);
            MostrarChaveAtual();
        }

        TextBlock TxtChaveAtual;
        void MostrarChaveAtual()
        {
            var c = Apoio.ChaveAtiva();
            if (TxtChaveAtual != null) TxtChaveAtual.Text = c == null ? "" : "💚 Chave de apoio ativa neste PC: " + c.Substring(0, 9) + "-••••-••••";
        }

        // =====================================================================================
        //  Anúncios e apoio
        // =====================================================================================
        async void IniciarAnuncios()
        {
            try
            {
                if (await Apoio.SemAnuncios()) return;
                foreach (var b in new[] { AnuncioRodape, AnuncioLateral, AnuncioProgresso, AnuncioRemover })
                    await Anuncios.Montar(b);
            }
            catch { }
        }

        void TirarAnuncios()
        {
            Anuncios.RemoverTodos();
            MostrarChaveAtual();
        }

        DispatcherTimer timerPix;

        void AbrirApoio()
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = "O Xerife PenVirtual é totalmente gratuito, para sempre. Os anúncios são dos patrocinadores e ajudam a manter a ferramenta assim.", TextWrapping = TextWrapping.Wrap, Foreground = CTexto });
            sp.Children.Add(new TextBlock { Text = "Se quiser, apoie com um Pix de R$ 10 e ganhe uma chave só sua, que tira os anúncios em qualquer computador que você quiser, sem precisar desvincular de nenhum.", TextWrapping = TextWrapping.Wrap, Foreground = CTexto, Margin = new Thickness(0, 10, 0, 0) });
            sp.Children.Add(new TextBlock { Text = "É só um apoio: nada muda nas funções da ferramenta.", TextWrapping = TextWrapping.Wrap, Foreground = CApagado, FontSize = 12, Margin = new Thickness(0, 10, 0, 0) });
            AbrirModal("Tirar os anúncios 💚", sp,
                new Tuple<string, bool, Action>("Agora não", false, null),
                new Tuple<string, bool, Action>("Já tenho uma chave", false, ModalChave),
                new Tuple<string, bool, Action>("Gerar Pix de R$ 10", true, GerarPix));
        }

        void ModalChave()
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = "Cole a chave que você recebeu ao apoiar. Ela funciona em qualquer computador.", TextWrapping = TextWrapping.Wrap, Foreground = CTexto });
            var tb = new TextBox { Style = (Style)FindResource("Campo"), Margin = new Thickness(0, 12, 0, 0), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 16, CharacterCasing = CharacterCasing.Upper, MaxLength = 30 };
            sp.Children.Add(tb);
            var msg = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 12 };
            sp.Children.Add(msg);
            Action ativar = null;
            ativar = async () =>
            {
                msg.Foreground = CApagado; msg.Text = "Conferindo a chave...";
                try
                {
                    var r = await Apoio.Ativar(tb.Text);
                    if (Apoio.B(r, "ok")) { FecharModal(); TirarAnuncios(); Aviso("Chave ativada 💚", "Obrigado pelo apoio! Os anúncios foram removidos deste computador."); }
                    else { msg.Foreground = CVermelho; msg.Text = Apoio.S(r, "mensagem") != "" ? Apoio.S(r, "mensagem") : Apoio.S(r, "message") != "" ? Apoio.S(r, "message") : "Chave não encontrada."; }
                }
                catch (Exception ex) { msg.Foreground = CVermelho; msg.Text = "Sem conexão com o site: " + ex.Message; }
            };
            tb.KeyDown += (s, a) => { if (a.Key == Key.Enter) ativar(); };
            AbrirModal("Ativar chave de apoio", sp,
                new Tuple<string, bool, Action>("Cancelar", false, null),
                new Tuple<string, bool, Action>("Ativar", true, () => ativar()), manterAberto: true);
            tb.Focus();
        }

        async void GerarPix()
        {
            var sp = new StackPanel();
            var st = new TextBlock { Text = "Gerando o Pix...", Foreground = CTexto };
            sp.Children.Add(st);
            AbrirModal("Pix de apoio • R$ 10,00", sp, new Tuple<string, bool, Action>("Fechar", false, () => { if (timerPix != null) timerPix.Stop(); }));
            Dictionary<string, object> r;
            try { r = await Apoio.CriarPix(); }
            catch (Exception ex) { st.Text = "Não consegui gerar o Pix agora: " + ex.Message; st.Foreground = CVermelho; return; }
            if (!Apoio.B(r, "ok")) { st.Text = Apoio.S(r, "message") != "" ? Apoio.S(r, "message") : "Não consegui gerar o Pix agora. Tente de novo mais tarde."; st.Foreground = CVermelho; return; }
            if (Apoio.B(r, "pago")) { PixPago(Apoio.S(r, "chave")); return; }
            string id = Apoio.S(r, "id");
            sp.Children.Clear();
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var qrBorda = new Border { Width = 190, Height = 190, Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(8) };
            string qr = Apoio.S(r, "qr");
            if (qr != "")
            {
                try
                {
                    var bi = new BitmapImage(); bi.BeginInit(); bi.StreamSource = new MemoryStream(Convert.FromBase64String(qr)); bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit();
                    qrBorda.Child = new Image { Source = bi };
                }
                catch { }
            }
            else qrBorda.Child = new TextBlock { Text = "PIX DE TESTE\naprova sozinho", TextAlignment = TextAlignment.Center, Foreground = Brushes.Black, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            g.Children.Add(qrBorda);
            var dir = new StackPanel { Margin = new Thickness(18, 0, 0, 0) };
            Grid.SetColumn(dir, 1);
            dir.Children.Add(new TextBlock { Text = "Abra o app do seu banco, escolha Pix e aponte a câmera para o QR Code, ou copie o código:", TextWrapping = TextWrapping.Wrap, Foreground = CTexto });
            var cc = new TextBox { Style = (Style)FindResource("Campo"), Text = Apoio.S(r, "copia_cola"), IsReadOnly = true, FontSize = 11, Margin = new Thickness(0, 10, 0, 6), MaxHeight = 60, TextWrapping = TextWrapping.Wrap };
            dir.Children.Add(cc);
            var copiar = new Button { Style = (Style)FindResource("BtnSec"), Content = "Copiar código Pix", HorizontalAlignment = HorizontalAlignment.Left };
            copiar.Click += (s, a) => { try { Clipboard.SetText(cc.Text); copiar.Content = "Copiado ✓"; } catch { } };
            dir.Children.Add(copiar);
            st = new TextBlock { Text = "⏳ Aguardando o pagamento...", Foreground = CAmarelo, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
            dir.Children.Add(st);
            g.Children.Add(dir);
            sp.Children.Add(g);
            sp.Children.Add(new TextBlock { Text = "Assim que o banco confirmar, sua chave aparece aqui. A ferramenta continua gratuita; isto é só um apoio.", TextWrapping = TextWrapping.Wrap, Foreground = CApagado, FontSize = 12, Margin = new Thickness(0, 12, 0, 0) });

            var inicio = DateTime.UtcNow;
            if (timerPix != null) timerPix.Stop();
            timerPix = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            bool consultando = false;
            var stFinal = st;
            timerPix.Tick += async (s, a) =>
            {
                if (consultando) return;
                if (Modal.Visibility != Visibility.Visible) { timerPix.Stop(); return; }
                if (DateTime.UtcNow - inicio > TimeSpan.FromMinutes(30)) { timerPix.Stop(); stFinal.Text = "O Pix venceu. Feche e gere outro se quiser."; stFinal.Foreground = CVermelho; return; }
                consultando = true;
                try
                {
                    var s2 = await Apoio.Status(id);
                    if (Apoio.B(s2, "pago")) { timerPix.Stop(); PixPago(Apoio.S(s2, "chave")); }
                }
                catch { }
                finally { consultando = false; }
            };
            timerPix.Start();
        }

        void PixPago(string chave)
        {
            TirarAnuncios();
            chave = Apoio.Normalizar(chave) ?? Apoio.ChaveAtiva() ?? "";
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = "Pagamento confirmado. Os anúncios já saíram deste computador!", TextWrapping = TextWrapping.Wrap, Foreground = CTexto });
            sp.Children.Add(new TextBlock { Text = "ESTA É A SUA CHAVE", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = CVerde, Margin = new Thickness(0, 14, 0, 6) });
            var caixa = new Border { CornerRadius = new CornerRadius(10), Background = Cor("#0D2219"), BorderBrush = CVerde, BorderThickness = new Thickness(1), Padding = new Thickness(14, 12, 14, 12) };
            caixa.Child = new TextBox { Text = chave, IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 22, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(caixa);
            sp.Children.Add(new TextBlock
            {
                Text = "Ela é sua e tira os anúncios em qualquer computador que você quiser: abra a ferramenta, vá em \"Como funciona\" → \"Tenho uma chave de apoio\" (ou no ✕ do anúncio → \"Já tenho uma chave\") e cole. Não precisa desvincular deste PC. Guarde-a bem!",
                TextWrapping = TextWrapping.Wrap, Foreground = Cor("#8A97AD"), FontSize = 12, Margin = new Thickness(0, 12, 0, 0),
            });
            AbrirModal("Obrigado pelo apoio! 💚", sp,
                new Tuple<string, bool, Action>("Salvar num arquivo", false, () => SalvarChave(chave)),
                new Tuple<string, bool, Action>("Copiar chave", false, () => { try { Clipboard.SetText(chave); } catch { } }),
                new Tuple<string, bool, Action>("Pronto", true, null), manterAberto: false);
        }

        void SalvarChave(string chave)
        {
            var d = new Microsoft.Win32.SaveFileDialog { FileName = "Minha chave Xerife Tech.txt", Filter = "Texto (*.txt)|*.txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop) };
            if (d.ShowDialog(this) == true)
            {
                File.WriteAllText(d.FileName, "Minha chave de apoio Xerife Tech (sem anúncios em qualquer computador)\r\n\r\n" + chave +
                    "\r\n\r\nComo usar: na ferramenta, clique no X do anúncio > \"Já tenho uma chave\" e cole.\r\nA ferramenta é gratuita; esta chave é só o apoio para tirar os anúncios dos patrocinadores.\r\n", new System.Text.UTF8Encoding(true));
            }
            PixPago(chave);
        }

        // =====================================================================================
        //  Modal
        // =====================================================================================
        void AbrirModal(string titulo, UIElement conteudo, params Tuple<string, bool, Action>[] botoes) { AbrirModal(titulo, conteudo, false, botoes); }

        void AbrirModal(string titulo, UIElement conteudo, Tuple<string, bool, Action> b1, Tuple<string, bool, Action> b2, bool manterAberto)
        { AbrirModal(titulo, conteudo, manterAberto, new[] { b1, b2 }); }

        void AbrirModal(string titulo, UIElement conteudo, Tuple<string, bool, Action> b1, Tuple<string, bool, Action> b2, Tuple<string, bool, Action> b3, bool manterAberto)
        { AbrirModal(titulo, conteudo, manterAberto, new[] { b1, b2, b3 }); }

        void AbrirModal(string titulo, UIElement conteudo, bool manterAberto, Tuple<string, bool, Action>[] botoes)
        {
            ModalTitulo.Text = titulo;
            ModalConteudo.Content = conteudo;
            ModalBotoes.Children.Clear();
            foreach (var b in botoes)
            {
                var btn = new Button { Content = b.Item1, Style = (Style)FindResource(b.Item2 ? "BtnPrim" : "BtnSec"), Margin = new Thickness(10, 0, 0, 0) };
                var acao = b.Item3; bool prim = b.Item2;
                btn.Click += (s, a) =>
                {
                    if (!(manterAberto && prim)) FecharModal();
                    if (acao != null) acao();
                };
                ModalBotoes.Children.Add(btn);
            }
            Anuncios.Ocultar(true);
            Modal.Visibility = Visibility.Visible;
            ModalCaixa.Opacity = 0;
            ModalCaixa.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        }

        void FecharModal()
        {
            Modal.Visibility = Visibility.Collapsed;
            ModalConteudo.Content = null;
            Anuncios.Ocultar(false);
        }

        // Aviso de responsabilidade: só na primeira vez que a ferramenta abre neste PC.
        string ArquivoAvisoAceito { get { return Path.Combine(Anuncios.PastaDados, "aviso-aceito.txt"); } }

        void AvisoPrimeiraVez()
        {
            if (File.Exists(ArquivoAvisoAceito)) return;
            var sp = new StackPanel { MaxWidth = 460 };
            sp.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = CTexto, Text = "Esta ferramenta mexe nas partições do disco e no boot do PC. Use por sua conta e risco." });
            sp.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = CTexto, Margin = new Thickness(0, 10, 0, 0), Text = "• Teste primeiro numa máquina virtual, em dual boot ou num PC secundário.\n• Faça backup dos seus arquivos antes.\n• Na dúvida, ou se você não souber resolver problemas de instalação do Windows, não faça." });
            AbrirModal("Antes de começar", sp, new Tuple<string, bool, Action>("Entendi", true, () =>
            {
                try { Directory.CreateDirectory(Anuncios.PastaDados); File.WriteAllText(ArquivoAvisoAceito, DateTime.Now.ToString("s")); } catch { }
            }));
        }

        void Aviso(string titulo, string texto)
        {
            AbrirModal(titulo, new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap, Foreground = CTexto }, new Tuple<string, bool, Action>("OK", true, null));
        }

        bool Confirmar(string titulo, string texto)
        {
            Anuncios.Ocultar(true);
            try { return MessageBox.Show(this, texto, titulo, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes; }
            finally { Anuncios.Ocultar(false); }
        }
    }
}
