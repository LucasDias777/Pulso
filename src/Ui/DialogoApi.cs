using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Pulso
{
    // Janela da chave da API da Anthropic (Configurações › Contas › API Anthropic): pôr, trocar ou remover a chave e
    // dizer o ciclo do crédito. Ao salvar, o Pulso confere a chave com a Anthropic, guarda no cofre (CofreDaApi),
    // instala o atalho claude-credito e grava o ciclo: é tudo o que a leitura dos créditos precisa.
    // O campo da chave é de senha: o que foi digitado não aparece, e uma chave já guardada nunca volta para a tela.
    // É a única janela do Pulso com campo de texto, então usa a caixa de texto do Windows por dentro, mas com o
    // desenho das Configurações em volta: sem moldura, nas cores do tema, campos e botões arredondados (pedido do
    // dono, 09/12/2026: a primeira versão, com os controles crus do Windows, destoava do resto).
    class DialogoApi : Form
    {
        // As cores vêm das Configurações (quem abre a janela), para os dois temas baterem com elas
        public class Tema
        {
            public bool Escuro;
            public Color Fundo, Cartao, Texto, Texto2, Destaque, SobreDestaque;

            public static Tema Padrao(bool escuro)
            {
                return escuro
                    ? new Tema { Escuro = true, Fundo = Paleta.Hex("#3d3d40"), Cartao = Paleta.Hex("#48484b"), Texto = Paleta.Hex("#f2f2f4"), Texto2 = Paleta.Hex("#b4b4bb"), Destaque = Paleta.Hex("#4cc2ff"), SobreDestaque = Color.Black }
                    : new Tema { Escuro = false, Fundo = Paleta.Hex("#f0f0f2"), Cartao = Color.White, Texto = Paleta.Hex("#1d1d1f"), Texto2 = Paleta.Hex("#62626a"), Destaque = Paleta.Hex("#0a64c8"), SobreDestaque = Color.White };
            }
        }

        // Verdadeiro quando a janela fecha com uma chave guardada nesta vez (nova, trocada ou movida do arquivo antigo)
        public bool Guardou { get; private set; }

        readonly Tema t;
        readonly Color linha, corErro, corCampo, corBotao, corBotaoSobre;
        readonly TextBox chave, credito, dia;
        readonly Campo campoChave, campoCredito, campoDia;
        readonly Label avisoChave, avisoCiclo;
        readonly BotaoPlano salvar, cancelar, remover, fechar;
        readonly TableLayoutPanel grade;
        readonly bool tinha, tinhaAntiga, mantida;
        bool ocupado;
        readonly Esmaecer esmaecer;

        public DialogoApi() : this(Tema.Padrao(true)) { }

        public DialogoApi(Tema tema)
        {
            t = tema;
            linha = Mistura(t.Texto, t.Fundo, 0.24);
            corErro = t.Escuro ? Paleta.Hex("#ff8676") : Paleta.Hex("#c42b1c");
            corCampo = t.Escuro ? Mistura(Color.Black, t.Fundo, 0.22) : Color.White;
            corBotao = Mistura(t.Texto, t.Fundo, 0.11);
            corBotaoSobre = Mistura(t.Texto, t.Fundo, 0.18);

            tinha = CofreDaApi.Tem;
            tinhaAntiga = CofreDaApi.TemAntiga;
            mantida = CofreDaApi.MantidaNoArquivo;
            double? creditoSalvo;
            int diaSalvo;
            CicloDaApi.Ler(out creditoSalvo, out diaSalvo);

            float k = DeviceDpi / 96f;
            Func<float, int> E = v => (int)Math.Round(v * k);
            Text = "API Anthropic".T();
            Font = new Font("Segoe UI", 9.75f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = t.Fundo;
            ForeColor = t.Texto;
            // A folga da direita é margem da grade, e não da janela: o ✕ fica no canto, e uma folga da janela seria somada
            // depois dele a cada ajuste de tamanho, alargando a janela sem parar
            Padding = new Padding(0, 0, 0, E(22));
            DoubleBuffered = true;

            int largura = E(440);
            var semi = new Font("Segoe UI Semibold", 9.75f);
            // A grade começa abaixo da faixa do título: assim ela não passa por baixo do ✕ do canto
            grade = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Location = new Point(E(24), E(58)), Margin = new Padding(0, 0, E(24), 0), BackColor = t.Fundo };
            grade.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, largura));

            Func<string, Color, Label> texto = (s, cor) => new Label { Text = s, AutoSize = true, MaximumSize = new Size(largura, 0), ForeColor = cor, BackColor = t.Fundo, Margin = new Padding(0) };
            Func<string, Label> rotulo = s => { var l = texto(s, t.Texto); l.Font = semi; l.Margin = new Padding(0, E(16), 0, E(6)); return l; };

            // Cabeçalho, direto na janela: o título e a faixa de cima arrastam a janela (não há moldura) e o ✕ fecha
            var titulo = new Label { Text = "Chave da API da Anthropic".T(), AutoSize = true, Font = new Font("Segoe UI Semibold", 14f), ForeColor = t.Texto, BackColor = t.Fundo, Location = new Point(E(24), E(18)), Margin = new Padding(0) };
            // O ✕ é o mesmo das Configurações: encostado no canto da janela, reto, vermelho com o X branco sob o cursor.
            // Fica direto na janela, fora da grade, e o OnResize o mantém no canto
            fechar = new BotaoPlano { Size = new Size(E(46), E(34)), Atras = t.Fundo, Normal = t.Fundo, Sobre = Paleta.Hex("#c42b1c"), Tinta = t.Texto2, TintaSobre = Color.White, Raio = 0, Xis = true, Zoom = k, TabStop = false, Margin = new Padding(0) };
            fechar.LinhaDaJanela = linha;
            fechar.ContornoDaJanela = () => cantoAMao ? Contorno() : null;
            Controls.Add(fechar);
            Controls.Add(titulo);
            MouseDown += Arrastar;
            titulo.MouseDown += Arrastar;

            grade.Controls.Add(texto("Com a chave, o Pulso instala o atalho claude-credito e mostra o gasto num anel.".T(), t.Texto2));

            // O aviso de onde a chave fica vem antes do campo, num cartão à parte: é o que a pessoa precisa saber antes
            // de colar um segredo num programa
            int dentro = largura - E(18) - E(16);
            var quadro = new Cartao { Atras = t.Fundo, Fundo = t.Cartao, Barra = t.Destaque, Raio = E(8), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(E(18), E(12), E(16), E(12)), Margin = new Padding(0, E(14), 0, 0), MinimumSize = new Size(largura, 0) };
            var linhas = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Location = new Point(E(18), E(12)), BackColor = t.Cartao, Margin = new Padding(0) };
            linhas.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, dentro));
            linhas.Controls.Add(new Label { Text = "A chave fica só neste computador".T(), AutoSize = true, MaximumSize = new Size(dentro, 0), Font = semi, ForeColor = t.Texto, BackColor = t.Cartao, Margin = new Padding(0, 0, 0, E(4)) });
            linhas.Controls.Add(new Label { Text = "Cifrada pelo Windows, para o seu usuário. Só é enviada à Anthropic.".T(), AutoSize = true, MaximumSize = new Size(dentro, 0), ForeColor = Mistura(t.Texto, t.Cartao, 0.82), BackColor = t.Cartao, Margin = new Padding(0) });
            quadro.Controls.Add(linhas);
            grade.Controls.Add(quadro);

            // A chave: o nome com o link para o Console à direita, o campo e, embaixo, a situação da chave guardada (quando
            // há uma) e o resultado da conferência ou o erro. Texto enxuto a pedido do dono (10/12/2026), como no desenho do artigo
            var cabecaChave = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0), BackColor = t.Fundo };
            cabecaChave.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, largura / 2));
            cabecaChave.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, largura - largura / 2));
            cabecaChave.Controls.Add(rotulo("Chave".T()), 0, 0);
            var link = new LinkLabel { Text = "Abrir o Console".T(), AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Margin = new Padding(0, E(16), 0, E(6)), BackColor = t.Fundo, LinkColor = t.Destaque, ActiveLinkColor = t.Texto, VisitedLinkColor = t.Destaque, LinkBehavior = LinkBehavior.HoverUnderline };
            link.LinkClicked += delegate { try { Process.Start("https://platform.claude.com/settings/keys"); } catch (Exception e) { Log.Erro("abrir o Console da Anthropic", e); } };
            cabecaChave.Controls.Add(link, 1, 0);
            grade.Controls.Add(cabecaChave);
            campoChave = NovoCampo(largura, E(36), E);
            chave = campoChave.Caixa;
            chave.UseSystemPasswordChar = true;
            chave.MaxLength = 400;
            grade.Controls.Add(campoChave);
            string situacao = tinha ? "Já há uma chave guardada. Deixe em branco para mantê-la, ou cole outra para trocar.".T()
                : mantida ? "A chave está no arquivo de texto ~/.secrets/anthropic.key, por escolha sua. Deixe em branco para mantê-la ali, ou cole outra para guardar no cofre do Windows.".T()
                : tinhaAntiga ? "Há uma chave no arquivo de texto antigo (~/.secrets/anthropic.key). Deixe em branco para movê-la para o cofre e apagar o arquivo, ou cole outra.".T()
                : null;
            if (situacao != null)
            {
                var dicaChave = texto(situacao, t.Texto2);
                dicaChave.Margin = new Padding(0, E(6), 0, 0);
                grade.Controls.Add(dicaChave);
            }
            avisoChave = texto("", corErro);
            avisoChave.Margin = new Padding(0, E(6), 0, 0);
            avisoChave.Visible = false;
            grade.Controls.Add(avisoChave);

            // O ciclo: crédito e dia lado a lado, com a explicação e o erro deles embaixo
            int esquerda = E(250);
            var ciclo = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0), BackColor = t.Fundo };
            ciclo.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, esquerda));
            ciclo.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, largura - esquerda));
            var rotCredito = rotulo("Crédito por mês".T());
            var rotDia = rotulo("Dia em que renova".T());
            rotCredito.MaximumSize = new Size(esquerda - E(12), 0);
            rotDia.MaximumSize = new Size(largura - esquerda, 0);
            ciclo.Controls.Add(rotCredito, 0, 0);
            ciclo.Controls.Add(rotDia, 1, 0);
            campoCredito = NovoCampo(E(150), E(36), E);
            credito = campoCredito.Caixa;
            credito.MaxLength = 12;
            credito.Text = creditoSalvo.HasValue ? creditoSalvo.Value.ToString("0.##", Idioma.Cultura) : "";
            campoDia = NovoCampo(E(96), E(36), E);
            campoDia.LarguraSetas = E(28);
            campoDia.Zoom = k;
            campoDia.CorSeta = t.Texto2;
            campoDia.SobreSeta = corBotaoSobre;
            campoDia.Passo = MudarDia;
            campoDia.PerformLayout();
            dia = campoDia.Caixa;
            dia.MaxLength = 2;
            dia.Text = diaSalvo.ToString(CultureInfo.InvariantCulture);
            ciclo.Controls.Add(campoCredito, 0, 1);
            ciclo.Controls.Add(campoDia, 1, 1);
            grade.Controls.Add(ciclo);
            // Com o plano do Claude conhecido, diz o valor que vale com o campo em branco (o mesmo que o atalho vai contar)
            string planoDoClaude;
            double? creditoDoPlano = ApiAnthropic.CreditoDoPlano(out planoDoClaude);
            var dicaCiclo = texto(planoDoClaude == null
                ? "Em branco, vale o crédito do seu plano do Claude (Max US$ 100, Ultra US$ 200).".T()
                : creditoDoPlano.HasValue
                ? "Em branco, vale o crédito do seu plano: US$ {0} (plano {1}).".T(creditoDoPlano.Value.ToString("0.##", Idioma.Cultura), planoDoClaude)
                : "O plano {0} não tem crédito de API: informe o crédito que você tem no Console.".T(planoDoClaude), t.Texto2);
            dicaCiclo.Margin = new Padding(0, E(6), 0, 0);
            grade.Controls.Add(dicaCiclo);
            avisoCiclo = texto("", corErro);
            avisoCiclo.Margin = new Padding(0, E(6), 0, 0);
            avisoCiclo.Visible = false;
            grade.Controls.Add(avisoCiclo);

            // Botões: remover à esquerda (só com chave guardada), cancelar e salvar à direita
            var pe = new Panel { Size = new Size(largura, E(34)), Margin = new Padding(0, E(22), 0, 0), BackColor = t.Fundo };
            salvar = NovoBotao("Salvar".T(), E, t.Destaque, Mistura(t.Texto, t.Destaque, 0.14), t.SobreDestaque);
            cancelar = NovoBotao("Cancelar".T(), E, corBotao, corBotaoSobre, t.Texto);
            remover = NovoBotao("Remover chave".T(), E, corBotao, corBotaoSobre, corErro);
            salvar.Location = new Point(largura - salvar.Width, 0);
            cancelar.Location = new Point(salvar.Left - E(8) - cancelar.Width, 0);
            remover.Location = new Point(0, 0);
            remover.Visible = tinha;
            pe.Controls.Add(remover);
            pe.Controls.Add(cancelar);
            pe.Controls.Add(salvar);
            grade.Controls.Add(pe);
            Controls.Add(grade);

            salvar.Click += delegate { Salvar(); };
            cancelar.Click += delegate { Close(); };
            fechar.Click += delegate { Close(); };
            remover.Click += delegate { Remover(); };
            chave.TextChanged += delegate { if (!ocupado) DizerChave(null, false); };
            credito.TextChanged += delegate { DizerCiclo(null); };
            dia.TextChanged += delegate { DizerCiclo(null); };
            esmaecer = new Esmaecer(this);   // abre e fecha suave (ver Esmaecer)
            AcceptButton = salvar;
            CancelButton = cancelar;
            ActiveControl = chave;
        }

        // ---------- peças ----------
        Campo NovoCampo(int w, int h, Func<float, int> E)
        {
            var c = new Campo(Font) { Margin = new Padding(0), Atras = t.Fundo, Fundo = corCampo, Linha = linha, Foco = t.Destaque, Erro = corErro, Tinta = t.Texto, Raio = E(6), Recuo = E(10) };
            c.Size = new Size(w, h);   // por último: é o tamanho que posiciona a caixa de texto, já com o recuo e a cor
            c.PerformLayout();
            return c;
        }

        BotaoPlano NovoBotao(string rotulo, Func<float, int> E, Color normal, Color sobre, Color tinta)
        {
            var b = new BotaoPlano { Text = rotulo, Font = Font, Atras = t.Fundo, Normal = normal, Sobre = sobre, Tinta = tinta, Raio = E(6) };
            b.Size = new Size(Math.Max(E(96), TextRenderer.MeasureText(rotulo, Font).Width + E(28)), E(34));
            return b;
        }

        static Color Mistura(Color cima, Color baixo, double quanto)
        {
            return Color.FromArgb(255, (int)Math.Round(cima.R * quanto + baixo.R * (1 - quanto)), (int)Math.Round(cima.G * quanto + baixo.G * (1 - quanto)), (int)Math.Round(cima.B * quanto + baixo.B * (1 - quanto)));
        }

        static GraphicsPath Redondo(RectangleF r, float raio)
        {
            float d = Math.Max(1, raio * 2);
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // Cartão arredondado com uma barra de destaque à esquerda (o aviso de onde a chave fica)
        class Cartao : Panel
        {
            public Color Atras, Fundo, Barra; public int Raio;
            public Cartao() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Atras);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new RectangleF(0, 0, Width - 1, Height - 1);
                using (var p = Redondo(r, Raio))
                {
                    using (var b = new SolidBrush(Fundo)) g.FillPath(b, p);
                    // A barra segue o canto arredondado: desenhada dentro do recorte do cartão
                    g.SetClip(p);
                    using (var b = new SolidBrush(Barra)) g.FillRectangle(b, 0, 0, Math.Max(3, Raio / 2), Height);
                    g.ResetClip();
                }
            }
        }

        // Caixa de texto do Windows, sem a moldura dela, dentro de um campo arredondado: a borda acende no foco e
        // fica vermelha quando o que foi digitado tem erro
        // Com Passo, o campo ganha duas setas à direita (cima e baixo), que somam e tiram um: é o campo do dia.
        // Segurar a seta repete, as setas do teclado e a roda do mouse fazem o mesmo, e ainda dá para digitar
        class Campo : Panel
        {
            public readonly TextBox Caixa;
            public Color Atras, Fundo, Linha, Foco, Erro, CorSeta, SobreSeta; public int Raio, Recuo, LarguraSetas;
            public float Zoom = 1;
            public Action<int> Passo;
            public Color Tinta { set { Caixa.ForeColor = value; } }
            bool comErro;
            public bool ComErro { get { return comErro; } set { if (comErro != value) { comErro = value; Invalidate(); } } }
            int setaSobre;   // 1 = cursor na de cima, -1 = na de baixo
            readonly Timer repete = new Timer();

            public Campo(Font fonte)
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Caixa = new TextBox { BorderStyle = BorderStyle.None, Font = fonte };
                Controls.Add(Caixa);
                Caixa.GotFocus += delegate { Invalidate(); };
                Caixa.LostFocus += delegate { Invalidate(); };
                Caixa.KeyDown += (s, e) =>
                {
                    if (Passo == null || (e.KeyCode != Keys.Up && e.KeyCode != Keys.Down)) return;
                    Passo(e.KeyCode == Keys.Up ? 1 : -1);
                    e.Handled = e.SuppressKeyPress = true;
                };
                Caixa.MouseWheel += (s, e) => { if (Passo != null && e.Delta != 0) Passo(e.Delta > 0 ? 1 : -1); };
                repete.Tick += delegate { repete.Interval = 70; if (Passo != null && setaSobre != 0) Passo(setaSobre); };
                Cursor = Cursors.IBeam;
            }

            int SetaEm(Point p)
            {
                if (Passo == null || p.X < Width - LarguraSetas || p.X >= Width || p.Y < 0 || p.Y >= Height) return 0;
                return p.Y < Height / 2 ? 1 : -1;
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                int s = SetaEm(e.Location);
                Cursor = s != 0 ? Cursors.Hand : Cursors.IBeam;
                if (s != setaSobre) { setaSobre = s; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); repete.Stop(); if (setaSobre != 0) { setaSobre = 0; Invalidate(); } }
            protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); repete.Stop(); }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                Caixa.Focus();
                int s = SetaEm(e.Location);
                if (s == 0 || e.Button != MouseButtons.Left) return;
                setaSobre = s;
                Passo(s);
                repete.Interval = 380;   // a primeira repetição espera mais, como no teclado
                repete.Start();
            }

            protected override void Dispose(bool disposing) { if (disposing) repete.Dispose(); base.Dispose(disposing); }

            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e);
                Caixa.BackColor = Fundo;
                int setas = Passo != null ? LarguraSetas : 0;
                Caixa.SetBounds(Recuo, (Height - Caixa.PreferredHeight) / 2, Math.Max(10, Width - 2 * Recuo - setas), Caixa.PreferredHeight);
            }

            protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Atras);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                using (var p = Redondo(r, Raio))
                {
                    using (var b = new SolidBrush(Fundo)) g.FillPath(b, p);
                    if (Passo != null)
                    {
                        float x0 = Width - LarguraSetas, meio = Height / 2f;
                        // A metade sob o cursor acende, dentro do recorte do campo para seguir o canto arredondado
                        if (setaSobre != 0)
                        {
                            g.SetClip(p);
                            using (var b = new SolidBrush(SobreSeta)) g.FillRectangle(b, x0, setaSobre > 0 ? 0 : meio, LarguraSetas, meio);
                            g.ResetClip();
                        }
                        using (var pen = new Pen(Linha, 1f)) g.DrawLine(pen, x0, 1, x0, Height - 2);
                        float cx = x0 + LarguraSetas / 2f, a = 3.6f * Zoom, h = 2f * Zoom;
                        foreach (int lado in new[] { 1, -1 })
                        {
                            float cy = lado > 0 ? meio / 2f + 1 : meio + meio / 2f - 1;
                            using (var pen = new Pen(setaSobre == lado ? Caixa.ForeColor : CorSeta, 1.5f * Zoom) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                                g.DrawLines(pen, new[] { new PointF(cx - a, cy + h * lado), new PointF(cx, cy - h * lado), new PointF(cx + a, cy + h * lado) });
                        }
                    }
                    bool forte = comErro || Caixa.Focused;
                    using (var pen = new Pen(comErro ? Erro : Caixa.Focused ? Foco : Linha, forte ? 1.6f : 1f)) g.DrawPath(pen, p);
                }
            }
        }

        // Botão arredondado, pintado aqui: o do Windows não aceita cor de fundo nem canto redondo
        class BotaoPlano : Button
        {
            public Color Atras, Normal, Sobre, Tinta; public int Raio;
            public Color? TintaSobre;   // cor do texto com o cursor em cima (o X branco sobre o vermelho)
            public bool Xis;            // desenha um X de fechar no lugar do texto, com o traço das Configurações
            public float Zoom = 1;
            // O ✕ do canto, quando o canto arredondado da janela é recortado por nós (Windows 10): a curva e a linha
            // da janela passam por dentro do botão, que as desenha. Devolve o contorno nos pontos da janela, ou nulo
            public Func<GraphicsPath> ContornoDaJanela;
            public Color LinhaDaJanela;
            bool dentro, apertado;
            public BotaoPlano() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; }
            protected override void OnMouseEnter(EventArgs e) { dentro = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { dentro = false; apertado = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnMouseDown(MouseEventArgs e) { apertado = true; Invalidate(); base.OnMouseDown(e); }
            protected override void OnMouseUp(MouseEventArgs e) { apertado = false; Invalidate(); base.OnMouseUp(e); }
            protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Atras);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color f = !Enabled ? Mistura(Normal, Atras, 0.45) : apertado ? Mistura(Tinta, Sobre, 0.12) : dentro ? Sobre : Normal;
                Color tinta = !Enabled ? Mistura(Tinta, f, 0.45) : (dentro || apertado) && TintaSobre.HasValue ? TintaSobre.Value : Tinta;
                var contorno = ContornoDaJanela != null ? ContornoDaJanela() : null;
                if (contorno != null)
                    using (contorno)
                    {
                        // Desenha nos pontos da janela: a cor só até a curva, e o trecho da linha por cima. O retângulo
                        // passa um ponto de cada lado para a beirada do botão não sair suavizada
                        g.TranslateTransform(-Left, -Top);
                        g.SetClip(contorno);
                        using (var b = new SolidBrush(f)) g.FillRectangle(b, Rectangle.Inflate(Bounds, 1, 1));
                        g.ResetClip();
                        using (var pen = new Pen(LinhaDaJanela)) g.DrawPath(pen, contorno);
                        g.ResetTransform();
                    }
                else if (Raio <= 0) g.Clear(f);   // reto: preenche tudo, sem o meio pixel de folga do canto arredondado
                else
                {
                    var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
                    using (var p = Redondo(r, Raio))
                    {
                        using (var b = new SolidBrush(f)) g.FillPath(b, p);
                        if (Focused && ShowFocusCues) using (var pen = new Pen(Mistura(Tinta, f, 0.7), 1.4f)) g.DrawPath(pen, p);
                    }
                }
                if (Xis)
                {
                    float cx = Width / 2f, cy = Height / 2f, s = 5 * Zoom;
                    using (var pen = new Pen(tinta, Math.Max(1, 1.2f * Zoom)))
                    {
                        g.DrawLine(pen, cx - s, cy - s, cx + s, cy + s);
                        g.DrawLine(pen, cx + s, cy - s, cx - s, cy + s);
                    }
                    return;
                }
                TextRenderer.DrawText(g, Text, Font, ClientRectangle, tinta, f, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }

        // ---------- janela sem moldura ----------
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        bool cantoAMao;   // Windows 10: o canto arredondado da janela é recortado aqui (ver Nativo.CantoAMao)

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            cantoAMao = Nativo.CantoAMao(Handle);
            RecortarCanto();
        }

        int RaioDaJanela { get { return (int)Math.Round(Nativo.RaioDoCanto * DeviceDpi / 96f); } }

        void RecortarCanto() { if (cantoAMao && IsHandleCreated) Nativo.RecortarCanto(Handle, Size, RaioDaJanela); }

        // A linha em volta da janela quando o canto é nosso. O recorte é duro (pixel dentro ou fora) e o traço é suave:
        // com meio ponto a mais de raio a curva passa por dentro dos pixels da beirada do recorte, e a suavização cai
        // para o lado de dentro. Com o mesmo raio, metade do traço caía fora do recorte e a linha sumia na curva
        GraphicsPath Contorno() { return Redondo(new RectangleF(0, 0, ClientSize.Width - 1, ClientSize.Height - 1), RaioDaJanela + 0.5f); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(linha))
            {
                if (!cantoAMao) { e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1); return; }
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = Contorno()) e.Graphics.DrawPath(pen, p);
            }
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); RecortarCanto(); Invalidate(); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            // O ✕ fica no canto de cima à direita, um pixel para dentro da linha da janela. A posição sai da grade, e
            // não do tamanho da janela: assim ele nunca passa da borda que a própria grade define
            if (fechar != null && grade != null)
            {
                fechar.Location = new Point(grade.Right + grade.Margin.Right - fechar.Width - 1, 1);
                fechar.BringToFront();
            }
            base.OnLayout(e);
        }

        void Arrastar(object quem, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); // WM_NCLBUTTONDOWN em HTCAPTION: o Windows move a janela
        }

        // ---------- avisos: cada um embaixo do campo de que fala ----------
        void DizerChave(string texto, bool erro)
        {
            avisoChave.Text = texto ?? "";
            avisoChave.ForeColor = erro ? corErro : t.Texto2;
            avisoChave.Visible = texto != null;
            campoChave.ComErro = erro && texto != null;
        }

        void DizerCiclo(string texto)
        {
            avisoCiclo.Text = texto ?? "";
            avisoCiclo.Visible = texto != null;
            if (texto == null) campoCredito.ComErro = campoDia.ComErro = false;
        }

        void Travar(bool sim)
        {
            ocupado = sim;
            // Só leitura, e não desativadas: a caixa de texto desativada do Windows fica cinza claro, fora do tema
            chave.ReadOnly = credito.ReadOnly = dia.ReadOnly = sim;
            salvar.Enabled = cancelar.Enabled = remover.Enabled = fechar.Enabled = !sim;
        }

        // Em branco = o crédito do plano. Aceita vírgula ou ponto, qualquer que seja o idioma
        bool LerCredito(out double? valor)
        {
            valor = null;
            string s = credito.Text.Trim().Replace("US$", "").Replace("$", "").Trim();
            if (s.Length == 0) return true;
            double v;
            if (!double.TryParse(s.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v) || v <= 0 || v > 1000000) return false;
            valor = v;
            return true;
        }

        // As setas do campo do dia: um a mais ou a menos, preso entre 1 e 31 (no mês sem esse dia, o ciclo usa o último;
        // ver CicloDaApi.Periodo). Com o campo vazio ou com letra, a seta de cima começa do 1 e a de baixo do 31
        void MudarDia(int passo)
        {
            if (ocupado) return;
            int v;
            if (int.TryParse(dia.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out v)) v = Math.Max(1, Math.Min(31, v + passo));
            else v = passo > 0 ? 1 : 31;
            dia.Text = v.ToString(CultureInfo.InvariantCulture);
            dia.SelectionStart = dia.Text.Length;
        }

        bool LerDia(out int valor)
        {
            return int.TryParse(dia.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out valor) && valor >= 1 && valor <= 31;
        }

        void Salvar()
        {
            if (ocupado || esmaecer.Fechando) return;
            DizerChave(null, false);
            DizerCiclo(null);
            double? valor;
            if (!LerCredito(out valor)) { DizerCiclo("O crédito precisa ser um número maior que zero, ou ficar em branco.".T()); campoCredito.ComErro = true; credito.Focus(); return; }
            int diaEscolhido;
            if (!LerDia(out diaEscolhido)) { DizerCiclo("O dia em que o crédito renova vai de 1 a 31.".T()); campoDia.ComErro = true; dia.Focus(); return; }

            string nova = chave.Text.Trim();
            bool daAntiga = false;
            if (nova.Length == 0)
            {
                // Sem digitar nada: com chave no cofre (ou mantida no arquivo antigo por escolha), só o ciclo muda; com a
                // do arquivo antigo sem essa escolha, ela vai para o cofre
                if (tinha || mantida) { Concluir(null, false, valor, diaEscolhido); return; }
                if (tinhaAntiga) { nova = CofreDaApi.LerAntiga() ?? ""; daAntiga = true; }
            }
            string errado = CofreDaApi.FormatoErrado(nova);
            if (errado != null) { DizerChave(errado.T(), true); chave.Focus(); return; }

            Travar(true);
            DizerChave("Conferindo a chave com a Anthropic…".T(), false);
            Task.Factory.StartNew(delegate
            {
                string motivo;
                var r = CofreDaApi.Conferir(nova, out motivo);
                Na(delegate
                {
                    Travar(false);
                    if (r == CofreDaApi.Resposta.Recusada)
                    {
                        DizerChave("A Anthropic recusou esta chave. Confira se ela foi copiada inteira e se não foi revogada.".T(), true);
                        chave.Focus();
                        return;
                    }
                    if (r == CofreDaApi.Resposta.SemResposta)
                    {
                        DizerChave(null, false);
                        var resp = MessageBox.Show(this, "Não deu para conferir a chave agora ({0}). Guardar mesmo assim?".T(motivo), "Pulso", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        if (resp != DialogResult.Yes) return;
                    }
                    Concluir(nova, daAntiga, valor, diaEscolhido);
                });
            });
        }

        // Guarda a chave (se veio uma), instala o atalho e grava o ciclo; só fecha se tudo deu certo
        void Concluir(string nova, bool daAntiga, double? valor, int diaEscolhido)
        {
            try
            {
                if (nova != null)
                {
                    CofreDaApi.Guardar(nova);
                    Guardou = true;
                    Config.Atual.ChaveDaApiNoArquivo = false;   // a chave nova vai para o cofre: a escolha de manter o arquivo acabou
                }
                CicloDaApi.Gravar(valor, diaEscolhido);
            }
            catch (Exception e)
            {
                Log.Erro("guardar a chave da API", e);
                DizerChave("Não foi possível guardar: {0}".T(e.GetBaseException().Message), true);
                return;
            }
            // Com a chave no cofre o atalho é o do Pulso. Quem manteve a chave no arquivo antigo fica com o atalho que
            // já usa, a não ser que não tenha nenhum
            if (CofreDaApi.Tem || !System.IO.File.Exists(AtalhoDaApi.Script))
            {
                string erro = AtalhoDaApi.Instalar();
                if (erro != null) { DizerChave(erro.T(), true); return; }
            }
            // O arquivo de texto antigo só sai depois de o atalho novo estar no lugar: o atalho de antes só sabe ler
            // dele, e apagar antes deixaria o computador sem chave se a instalação falhasse
            if (nova != null && (daAntiga || tinhaAntiga)) CofreDaApi.ApagarAntiga();
            chave.Clear();
            DialogResult = DialogResult.OK;
            Close();
        }

        void Remover()
        {
            if (ocupado || esmaecer.Fechando) return;
            var resp = MessageBox.Show(this, "Remover a chave deste computador? O atalho claude-credito para de funcionar até você pôr outra. O registro do que já foi gasto continua.".T(), "Pulso", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (resp != DialogResult.Yes) return;
            try { CofreDaApi.Apagar(); }
            catch (Exception e)
            {
                Log.Erro("remover a chave da API", e);
                DizerChave("Não foi possível remover: {0}".T(e.GetBaseException().Message), true);
                return;
            }
            chave.Clear();
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Conferindo a chave: a resposta chegaria numa janela fechada
            if (ocupado) { e.Cancel = true; return; }
            base.OnFormClosing(e);   // aqui o Esmaecer segura o fechamento até a janela sumir
        }

        protected override void OnLoad(EventArgs e)
        {
            // O ícone já carregado das Configurações: extrair do exe a cada abertura custava uns 80 ms antes de a janela aparecer
            if (Owner != null && Owner.Icon != null) Icon = Owner.Icon;
            base.OnLoad(e);
        }

        void Na(Action a)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { try { BeginInvoke(a); } catch (InvalidOperationException) { } }
            else a();
        }
    }
}
