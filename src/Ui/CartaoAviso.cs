using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pulso
{
    class Aviso
    {
        public string Provedor, Titulo, Subtitulo, Status, Proxima;
        public Color? CorStatus;     // nulo = verde (cota disponível)
        public Som Som;
        public Action Clique;        // clicar no cartão (ex.: ir para a janela da sessão)
        public DateTime Chegou;      // UTC; guardado em tela cheia, vale por 15 min
        public bool Previa;          // botão Pré-visualizar: é pedido, aparece mesmo com a cápsula oculta
        public Novidade Versao;      // cartão de versão nova, com o que mudou e o botão de instalar, no lugar do aviso comum
    }

    // Cartão de aviso ao lado do notch: 246×128,
    // borda de 1 px, cantos de 16, cauda de 34×32 apontando para o anel do provedor, entra em 0,18 s
    // subindo 5 px e fica 6 s (o mouse em cima segura). Avisos chegam em fila, um de cada vez.
    // O de versão nova (pedido do dono, 10/12/2026: a proposta D) tem 300 de largura e a altura do conteúdo: o logo, a
    // versão, até três mudanças e os botões Instalar agora e Depois. Instalando, o arco do logo vira o andamento e o
    // cartão fica até acabar; pronto, o Pulso reabre na versão nova.
    class CartaoAviso : Form, IAndamento
    {
        readonly NotchJanela notch;
        readonly Superficie sup = new Superficie();
        readonly Queue<Aviso> fila = new Queue<Aviso>();
        readonly Timer relogio = new Timer { Interval = 16 };
        Aviso atual;
        DateTime inicio;
        bool sobre, sobreFechar;
        string sobreBotao;           // "principal" ou "secundario", no cartão de versão nova
        Rectangle janela;
        RectangleF cartaoLocal, fecharLocal, principalLocal, secundarioLocal;
        static readonly TimeSpan Duracao = TimeSpan.FromSeconds(6);
        static readonly TimeSpan DuracaoDaVersao = TimeSpan.FromSeconds(20);
        static readonly TimeSpan Validade = TimeSpan.FromMinutes(15);

        // Cartão de versão nova: onde está a instalação
        enum Fase { Anuncio, Instalando, Pronta, Falhou }
        Fase fase;
        int pct, andarAte;
        string passo, motivo;

        public CartaoAviso(NotchJanela notch)
        {
            this.notch = notch;
            notch.SaiuDaTelaCheia += delegate { if (atual == null && fila.Count > 0) Proximo(); };
            // A instalação em curso não sai com a cápsula: ela não para no meio, e o cartão é o único sinal dela
            notch.Ocultou += delegate { fila.Clear(); if (atual != null && !Instalando) Proximo(); };
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "Pulso — aviso";
            Size = new Size(1, 1);
            Location = new Point(-32000, -32000);
            relogio.Tick += delegate { Tique(); };
        }

        bool Instalando { get { return atual != null && atual.Versao != null && (fase == Fase.Instalando || fase == Fase.Pronta); } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style = Nativo.WS_POPUP;
                cp.ExStyle |= Nativo.WS_EX_LAYERED | Nativo.WS_EX_TOOLWINDOW | Nativo.WS_EX_TOPMOST | Nativo.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Nativo.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Nativo.MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        public void Mostrar(Aviso a)
        {
            // Cápsula oculta pelo atalho, pela bandeja ou na partida com o Windows: quem a escondeu não quer ser
            // interrompido, nem com cartão nem com som. O aviso é descartado, não guardado — ao mostrar a cápsula,
            // os anéis já dizem como está, e um "chegou a 80%" de meia hora atrás só confundiria
            if (notch.OcultoPeloAtalho && !a.Previa) return;
            a.Chegou = DateTime.UtcNow;
            fila.Enqueue(a);
            if (atual == null) Proximo();
        }

        public void MostrarVersao(Novidade n) { Mostrar(new Aviso { Versao = n, Previa = n.Previa, Som = Som.Renovacao }); }

        void Proximo()
        {
            // Jogo, vídeo, apresentação: não interrompe; a fila espera a tela cheia acabar (SaiuDaTelaCheia),
            // e o que ficou mais de 15 min esperando já não diz nada
            while (fila.Count > 0 && DateTime.UtcNow - fila.Peek().Chegou > Validade) fila.Dequeue();
            if (fila.Count == 0 || notch.TelaCheia)
            {
                atual = null;
                relogio.Stop();
                if (Visible) Hide();
                return;
            }
            atual = fila.Dequeue();
            inicio = DateTime.UtcNow;
            sobre = sobreFechar = false;
            sobreBotao = null;
            fase = Fase.Anuncio;
            pct = andarAte = 0;
            passo = motivo = null;
            Sons.Tocar(atual.Som);
            relogio.Interval = 16;
            relogio.Start();
            Renderizar();
        }

        TimeSpan DuracaoDoAtual
        {
            get { return atual.Versao == null ? Duracao : fase == Fase.Anuncio ? DuracaoDaVersao : TimeSpan.MaxValue; }
        }

        void Tique()
        {
            if (atual == null) return;
            var passou = DateTime.UtcNow - inicio;
            if (sobre) inicio = DateTime.UtcNow - TimeSpan.FromMilliseconds(Math.Min(passou.TotalMilliseconds, 1000));
            else if (passou > DuracaoDoAtual) { Proximo(); return; }
            if (passou.TotalMilliseconds <= 200) Renderizar();
            else if (relogio.Interval != 200) { relogio.Interval = 200; Renderizar(); }
            // Passo sem medida (git, compilação): o arco anda sozinho, um ponto a cada volta, sem chegar ao fim do passo
            else if (atual.Versao != null && fase == Fase.Instalando && pct < andarAte) { pct++; Renderizar(); }
        }

        // ---------- desenho ----------
        class Tons { public Color Card, Linha, Tinta, Suave, Verde, VerdeSobre, SobreVerde, Hover, Erro, Item, Ponto; }

        static Tons Cores()
        {
            bool escuro = Paleta.Atual == Paleta.Escura;
            return new Tons
            {
                Card = escuro ? Paleta.Hex("#0a0a0a") : Color.White,
                Linha = escuro ? Paleta.Hex("#242424") : Paleta.Hex("#e4e4e8"),
                Tinta = escuro ? Color.White : Paleta.Hex("#1d1d1f"),
                Suave = escuro ? Paleta.Hex("#c8c8c8") : Paleta.Hex("#3c3c43"),
                Verde = escuro ? Paleta.Hex("#00ff88") : Paleta.Hex("#007d42"),
                VerdeSobre = escuro ? Paleta.Hex("#66ffb4") : Paleta.Hex("#00964f"),
                SobreVerde = escuro ? Paleta.Hex("#04130b") : Color.White,
                Hover = escuro ? Paleta.Hex("#383838") : Paleta.Hex("#e6e6e9"),
                Erro = escuro ? Paleta.Hex("#ff8676") : Paleta.Hex("#c42b1c"),
                Item = escuro ? Paleta.Hex("#e6e6e6") : Paleta.Hex("#2c2c30"),
                Ponto = escuro ? Paleta.Hex("#5a5a5a") : Paleta.Hex("#b0b0b6"),
            };
        }

        const float LarguraDaVersao = 300;

        void Renderizar()
        {
            if (atual == null || IsDisposed) return;
            if (!IsHandleCreated) CreateHandle();
            float s = notch.EscalaCartao; // como o cartão de consumo: não encolhe com o notch Pequeno
            var borda = notch.BordaAtual;
            bool preso = notch.Visible;
            var k = Cores();
            // Tamanho do cartão em unidades lógicas: o aviso comum é fixo; o de versão nova segue o conteúdo
            bool versao = atual.Versao != null;
            float cw = versao ? LarguraDaVersao : 246;
            float ch = versao ? (float)Math.Ceiling(DesenharVersao(null, 0, 0, cw * s, s, k) / s) : 128;
            float W = (cw + 34) * s, H = (ch + 22) * s;
            var corpo = notch.CorpoTela;
            var area = notch.AreaTrabalho;
            PointF alvo = notch.CentroDoAnel(atual.Provedor) ?? new PointF(corpo.X + corpo.Width / 2, corpo.Y + corpo.Height / 2);
            float x, y;
            if (!preso)
            {
                // Notch oculto (modo Ocultar, ou a prévia com ele oculto): cartão solto, encostado na borda de sempre
                switch (borda)
                {
                    case Borda.Esquerda: x = area.Left + 8 * s; y = area.Top + (area.Height - H) / 2; break;
                    case Borda.Cima: x = area.Left + (area.Width - W) / 2; y = area.Top + 8 * s; break;
                    case Borda.Baixo: x = area.Left + (area.Width - W) / 2; y = area.Bottom - H - 8 * s; break;
                    default: x = area.Right - W - 8 * s; y = area.Top + (area.Height - H) / 2; break;
                }
            }
            else
            {
                switch (borda)
                {
                    case Borda.Esquerda: x = corpo.Right; y = alvo.Y - H / 2; break;
                    case Borda.Cima: x = alvo.X - W / 2; y = corpo.Bottom; break;
                    case Borda.Baixo: x = alvo.X - W / 2; y = corpo.Top - H; break;
                    default: x = corpo.Left - W; y = alvo.Y - H / 2; break;
                }
            }
            x = Math.Max(area.Left, Math.Min(area.Right - W, x));
            y = Math.Max(area.Top, Math.Min(area.Bottom - H, y));

            double t = Math.Min(1, (DateTime.UtcNow - inicio).TotalMilliseconds / 180);
            double e = 1 - Math.Pow(1 - t, 3);
            float sobe = (float)(5 * s * (1 - e));
            janela = new Rectangle((int)Math.Round(x), (int)Math.Round(y + sobe), (int)Math.Ceiling(W), (int)Math.Ceiling(H));

            using (var g = sup.Abrir(janela.Width, janela.Height))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // Posição do cartão e da cauda dentro da janela (unidades lógicas × s). A cauda fica no meio do lado
                // virado para a cápsula: no aviso comum (246×128), em 245,59 à direita e 123,0 / 123,127 em cima e embaixo
                float cx, cy; string cauda = null; float tx = 0, ty = 0, meio = 11 + (ch - 32) / 2;
                if (!preso) { cx = 17; cy = 11; }
                else switch (borda)
                {
                    case Borda.Esquerda: cx = 34; cy = 11; cauda = "M34 0C34 8 15 12 0 16C15 20 34 24 34 32Z"; tx = 1; ty = meio; break;
                    case Borda.Cima: cx = 17; cy = 22; cauda = "M0 23C8 23 12 9 17 0C22 9 26 23 34 23Z"; tx = cw / 2; ty = 0; break;
                    case Borda.Baixo: cx = 17; cy = 0; cauda = "M0 0C8 0 12 14 17 23C22 14 26 0 34 0Z"; tx = cw / 2; ty = ch - 1; break;
                    default: cx = 0; cy = 11; cauda = "M0 0C0 8 19 12 34 16C19 20 0 24 0 32Z"; tx = cw - 1; ty = meio; break;
                }
                cartaoLocal = new RectangleF(cx * s, cy * s, cw * s, ch * s);
                using (var b = new SolidBrush(k.Card))
                {
                    if (cauda != null)
                        using (var p = Svg.Interpretar(cauda))
                        using (var m = new Matrix())
                        {
                            m.Translate(tx * s, ty * s); m.Scale(s, s);
                            p.Transform(m);
                            g.FillPath(b, p);
                        }
                    using (var p = Arred(cartaoLocal, 16 * s)) g.FillPath(b, p);
                }
                using (var p = Arred(RectangleF.Inflate(cartaoLocal, -0.5f * s, -0.5f * s), 16 * s))
                using (var pen = new Pen(k.Linha, Math.Max(1, s))) g.DrawPath(pen, p);

                if (versao) DesenharVersao(g, cartaoLocal.X, cartaoLocal.Y, cartaoLocal.Width, s, k);
                else DesenharAviso(g, s, k);
            }
            sup.Mostrar(Handle, janela.X, janela.Y, (byte)Math.Round(255 * e));
            if (!Visible) { Show(); Nativo.SetWindowPos(Handle, Nativo.HWND_TOPMOST, 0, 0, 0, 0, Nativo.SWP_NOMOVE | Nativo.SWP_NOSIZE | Nativo.SWP_NOACTIVATE); }
        }

        void DesenharAviso(Graphics g, float s, Tons k)
        {
            principalLocal = secundarioLocal = RectangleF.Empty;
            float px = cartaoLocal.X + 15 * s, py = cartaoLocal.Y + 13 * s;
            var titulo = Tx.Novo("Segoe UI", 700, 14 * s, 14 * 1.35f * s);
            var sub = Tx.Novo("Segoe UI", 400, 11 * s, 11 * 1.35f * s);
            var st = Tx.Novo("Segoe UI", 400, 12 * s, 12 * 1.35f * s);
            float hCab = titulo.Linha + (string.IsNullOrEmpty(atual.Subtitulo) ? 0 : sub.Linha);
            using (var ic = Glifos.Caminho(atual.Provedor, px + 10.5f * s, py + hCab / 2, 21 * s))
            using (var b = new SolidBrush(k.Tinta)) g.FillPath(b, ic);
            float hx = px + 30 * s, larg = cartaoLocal.Right - 15 * s - 30 * s + 6 * s - hx - 4 * s;
            Tx.Linha(g, titulo, atual.Titulo, k.Tinta, k.Card, hx, py, Tx.Alinhar.Esquerda, larg);
            if (!string.IsNullOrEmpty(atual.Subtitulo)) Tx.Linha(g, sub, atual.Subtitulo, k.Suave, k.Card, hx, py + titulo.Linha, Tx.Alinhar.Esquerda, larg);

            fecharLocal = new RectangleF(cartaoLocal.Right - 15 * s - 30 * s + 6 * s, py - 4 * s, 30 * s, 30 * s);
            DesenharFechar(g, s, k);

            float sy = py + hCab + 13 * s;
            Color cs = atual.CorStatus ?? k.Verde;
            using (var b = new SolidBrush(cs)) g.FillEllipse(b, px, sy + (st.Linha - 8 * s) / 2, 8 * s, 8 * s);
            Tx.Linha(g, st, atual.Status, cs, k.Card, px + 16 * s, sy, Tx.Alinhar.Esquerda, cartaoLocal.Right - 15 * s - px - 16 * s);
            if (!string.IsNullOrEmpty(atual.Proxima))
                Tx.Linha(g, sub, atual.Proxima, k.Suave, k.Card, px + 16 * s, sy + st.Linha + 8 * s, Tx.Alinhar.Esquerda, cartaoLocal.Right - 15 * s - px - 16 * s);
        }

        // Botão de dispensar: 30×30, raio 7, X de 13 px
        void DesenharFechar(Graphics g, float s, Tons k)
        {
            if (sobreFechar) using (var p = Arred(fecharLocal, 7 * s)) using (var b = new SolidBrush(k.Hover)) g.FillPath(b, p);
            float fx = fecharLocal.X + fecharLocal.Width / 2, fy = fecharLocal.Y + fecharLocal.Height / 2, d = 5 * s;
            using (var pen = new Pen(sobreFechar ? k.Tinta : k.Suave, 1.8f * s * 13 / 16) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, fx - d, fy - d, fx + d, fy + d);
                g.DrawLine(pen, fx + d, fy - d, fx - d, fy + d);
            }
        }

        // Cartão de versão nova a partir do canto (x0, y0), com largura w (px). g nulo = só mede. Devolve a altura (px)
        float DesenharVersao(Graphics g, float x0, float y0, float w, float s, Tons k)
        {
            var n = atual.Versao;
            var titulo = Tx.Novo("Segoe UI", 700, 15 * s, 15 * 1.35f * s);
            var sub = Tx.Novo("Segoe UI", 400, 11 * s, 11 * 1.35f * s);
            var item = Tx.Novo("Segoe UI", 400, 12 * s, 12 * 1.35f * s);
            var forte = Tx.Novo("Segoe UI", 700, 12 * s, 12 * 1.35f * s);
            float px = x0 + 16 * s, py = y0 + 15 * s, dentro = w - 32 * s, logo = 34 * s;

            // Cabeçalho: o logo (o arco é o andamento durante a instalação), a versão e onde ela está. O X some enquanto
            // instala: a instalação não para no meio
            fecharLocal = fase == Fase.Instalando || fase == Fase.Pronta ? RectangleF.Empty : new RectangleF(x0 + w - 15 * s - 30 * s + 6 * s, py - 4 * s, 30 * s, 30 * s);
            if (g != null)
            {
                float arco = fase == Fase.Instalando ? pct / 100f : fase == Fase.Pronta ? 1 : Glifos.ArcoDoLogo;
                Glifos.Logo(g, px, py, logo, arco);
                float hx = px + logo + 11 * s, larg = x0 + w - 15 * s - 30 * s + 6 * s - hx - 4 * s;
                float ty = py + (logo - titulo.Linha - sub.Linha) / 2;
                Tx.Linha(g, titulo, n.Versao != null ? "Pulso " + n.Versao : "Pulso", k.Tinta, k.Card, hx, ty, Tx.Alinhar.Esquerda, larg);
                string sobreVersao;
                Color cor = k.Suave;
                switch (fase)
                {
                    case Fase.Instalando: sobreVersao = "Atualizando · {0}%".T(pct); break;
                    case Fase.Pronta: sobreVersao = "Instalado, reabrindo…".T(); break;
                    case Fase.Falhou: sobreVersao = "Não foi possível atualizar o Pulso".T(); cor = k.Erro; break;
                    default:
                        sobreVersao = n.Versao != null ? "Versão nova · você está na {0}".T(Instalacao.Versao)
                            : n.Mudancas == 1 ? "1 mudança nova no GitHub".T() : "{0} mudanças novas no GitHub".T(n.Mudancas);
                        break;
                }
                Tx.Linha(g, sub, sobreVersao, cor, k.Card, hx, ty + titulo.Linha, Tx.Alinhar.Esquerda, larg);
                if (!fecharLocal.IsEmpty) DesenharFechar(g, s, k);
            }
            float y = py + logo;

            // Meio: o que mudou, ou o motivo do erro
            float hMeio = 0;
            string erro = fase == Fase.Falhou ? (motivo ?? "") + " " + "O Pulso continua na versão de antes.".T() : null;
            if (erro != null) hMeio = Tx.Paragrafo(null, item, erro.Trim(), k.Suave, k.Card, 0, 0, dentro);
            else if (n.Itens.Count > 0) hMeio = n.Itens.Count * item.Linha + (n.Itens.Count - 1) * 4 * s;
            if (hMeio > 0)
            {
                y += 12 * s;
                if (g != null) using (var pen = new Pen(k.Linha, Math.Max(1, s))) g.DrawLine(pen, px, y, x0 + w - 16 * s, y);
                y += 12 * s;
                if (g != null)
                {
                    if (erro != null) Tx.Paragrafo(g, item, erro.Trim(), k.Suave, k.Card, px, y, dentro);
                    else
                        for (int i = 0; i < n.Itens.Count; i++)
                        {
                            float iy = y + i * (item.Linha + 4 * s);
                            using (var b = new SolidBrush(k.Ponto)) g.FillEllipse(b, px + 1 * s, iy + item.Linha / 2 - 2.5f * s, 5 * s, 5 * s);
                            Tx.Linha(g, item, n.Itens[i], k.Item, k.Card, px + 14 * s, iy, Tx.Alinhar.Esquerda, dentro - 14 * s);
                        }
                }
                y += hMeio;
            }

            // Embaixo: os botões, ou o passo da instalação
            y += 14 * s;
            float hb = 28 * s;
            principalLocal = secundarioLocal = RectangleF.Empty;
            if (fase == Fase.Anuncio || fase == Fase.Falhou)
            {
                string tp = fase == Fase.Anuncio ? "Instalar agora".T() : "Tentar de novo".T();
                string ts = fase == Fase.Anuncio ? "Depois".T() : "Fechar".T();
                principalLocal = new RectangleF(px, y, Tx.Largura(forte, tp) + 28 * s, hb);
                secundarioLocal = new RectangleF(principalLocal.Right + 6 * s, y, Tx.Largura(item, ts) + 22 * s, hb);
                if (g != null)
                {
                    Color fp = sobreBotao == "principal" ? k.VerdeSobre : k.Verde;
                    using (var p = Arred(principalLocal, 8 * s)) using (var b = new SolidBrush(fp)) g.FillPath(b, p);
                    Tx.Linha(g, forte, tp, k.SobreVerde, fp, principalLocal.X + principalLocal.Width / 2, principalLocal.Y + (hb - forte.Linha) / 2, Tx.Alinhar.Centro, 0);
                    Color fs = k.Card;
                    if (sobreBotao == "secundario") { fs = k.Hover; using (var p = Arred(secundarioLocal, 8 * s)) using (var b = new SolidBrush(fs)) g.FillPath(b, p); }
                    Tx.Linha(g, item, ts, sobreBotao == "secundario" ? k.Tinta : k.Suave, fs, secundarioLocal.X + secundarioLocal.Width / 2, secundarioLocal.Y + (hb - item.Linha) / 2, Tx.Alinhar.Centro, 0);
                }
            }
            else if (g != null)
                Tx.Linha(g, item, fase == Fase.Pronta ? "Reabrindo o Pulso…".T() : passo, k.Suave, k.Card, px, y + (hb - item.Linha) / 2, Tx.Alinhar.Esquerda, dentro);
            y += hb + 15 * s;
            return y - y0;
        }

        static GraphicsPath Arred(RectangleF r, float raio)
        {
            float d = raio * 2;
            var p = new GraphicsPath();
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------- instalação pelo cartão (chamados da thread do trabalho) ----------
        public void Etapa(int p, string texto) { NaTela(delegate { Passo(p, texto, 0); }); System.Threading.Thread.Sleep(280); }
        public void Progresso(int p, string texto) { NaTela(delegate { Passo(p, texto, 0); }); }
        public void Andando(int de, int ate, string texto) { NaTela(delegate { Passo(de, texto, ate - 1); }); }

        void Passo(int p, string texto, int ate)
        {
            if (atual == null || atual.Versao == null || fase != Fase.Instalando) return;
            pct = Math.Max(pct, Math.Min(100, p));
            passo = texto;
            andarAte = ate;
            Renderizar();
        }

        void NaTela(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        void Instalar()
        {
            fase = Fase.Instalando;
            pct = andarAte = 0;
            passo = "Preparando…".T();
            motivo = null;
            sobreBotao = null;
            Renderizar();
            if (atual.Versao.Previa) { FingirInstalacao(); return; }
            if (Atualizacao.AplicarNo(this, Terminou)) return;
            fase = Fase.Falhou;
            motivo = "A atualização não começou. Tente de novo em instantes.".T();
            Renderizar();
        }

        // Fim do trabalho (na thread dele): deu certo, mostra "instalado" um instante e reabre; falhou, diz por quê
        void Terminou(string erro)
        {
            NaTela(delegate
            {
                if (atual == null || atual.Versao == null) return;
                if (erro != null) { fase = Fase.Falhou; motivo = erro; Renderizar(); return; }
                fase = Fase.Pronta;
                pct = 100;
                Renderizar();
                bool previa = atual.Versao.Previa;
                var espera = new Timer { Interval = 1400 };
                espera.Tick += delegate
                {
                    espera.Dispose();
                    if (previa) Proximo();
                    else Atualizacao.Concluir();
                };
                espera.Start();
            });
        }

        // Prévia (--previa-atualizacao): os mesmos passos e tempos de uma atualização pelo download, sem baixar nada
        void FingirInstalacao()
        {
            System.Threading.Tasks.Task.Factory.StartNew(delegate
            {
                Etapa(2, "Preparando…".T());
                for (int i = 4; i <= 80; i += 4)
                {
                    Progresso(i, "Baixando a versão nova… {0} de {1}".T((i * 580 / 80).ToString("N0", Idioma.Cultura) + " KB", "580 KB"));
                    System.Threading.Thread.Sleep(110);
                }
                Etapa(85, "Conferindo o arquivo baixado…".T());
                Etapa(92, "Instalando a versão nova…".T());
                Etapa(100, "Pronto.".T());
                Terminou(null);
            });
        }

        // ---------- mouse ----------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool noCartao = cartaoLocal.Contains(e.Location), noFechar = !fecharLocal.IsEmpty && fecharLocal.Contains(e.Location);
            string botao = principalLocal.Contains(e.Location) ? "principal" : secundarioLocal.Contains(e.Location) ? "secundario" : null;
            bool clicavel = noFechar || botao != null || (atual != null && atual.Versao == null && atual.Clique != null);
            Cursor = noCartao && clicavel ? Cursors.Hand : Cursors.Default;
            if (noCartao != sobre || noFechar != sobreFechar || botao != sobreBotao) { sobre = noCartao; sobreFechar = noFechar; sobreBotao = botao; Renderizar(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (sobre || sobreFechar || sobreBotao != null) { sobre = sobreFechar = false; sobreBotao = null; Renderizar(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (atual == null || e.Button != MouseButtons.Left || !cartaoLocal.Contains(e.Location)) return;
            var a = atual;
            if (a.Versao != null)
            {
                // Cartão de versão nova: só os botões e o X fazem algo; clicar no resto não o fecha por engano
                if ((!fecharLocal.IsEmpty && fecharLocal.Contains(e.Location)) || secundarioLocal.Contains(e.Location)) Proximo();
                else if (principalLocal.Contains(e.Location)) Instalar();
                return;
            }
            if (!fecharLocal.Contains(e.Location) && a.Clique != null)
                try { a.Clique(); } catch (Exception ex) { Log.Erro("clique no aviso", ex); }
            Proximo();
        }

        // Diagnóstico (--captura): o cartão que está na tela, como foi desenhado, sem fotografar a tela
        public void Fotografar(string arquivo) { if (atual != null && Visible) sup.Salvar(arquivo); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { relogio.Dispose(); sup.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
