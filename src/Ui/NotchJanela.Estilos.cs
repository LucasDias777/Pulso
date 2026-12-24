using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace Pulso
{
    // Os outros desenhos da cápsula (Aparência › Estilo): Vidro, Órbita e Placar. Só a forma muda: as cores, o cartão, o
    // botão de configurações e todas as opções são os da Cápsula. Medidas em unidades lógicas × s, como lá.
    partial class NotchJanela
    {
        Estilo estilo;
        float sRec = 1;                                      // recolhidos: não encolhem com o Pequeno, senão não se lê o nível
        float[] realce = new float[0];                       // 0..1 por provedor: o destaque de quem está sob o cursor
        float botao; float botaoDe; bool botaoAberto; DateTime botaoInicio;   // o botão de configurações entrando e saindo
        DateTime realceEm;
        bool mexendo;                                        // destaque ou botão no meio do caminho
        bool semTransicao;                                   // fotos: tudo já no lugar
        int ladoBotao = 1;                                   // 1 = no fim da peça; -1 = no começo, quando no fim não cabe
        PointF ultimoMouse;
        int slotDepois = -1;
        readonly Timer trocaDepois = new Timer { Interval = 90 };

        // Lâmina do Placar: o que ela mostra e a virada em curso
        class Folha { public string De, Texto; public DateTime Inicio; public double Dura; }
        readonly Dictionary<string, Folha> folhas = new Dictionary<string, Folha>();
        readonly Dictionary<string, Bitmap> laminas = new Dictionary<string, Bitmap>();

        // ---------- geometria ----------

        // Ao longo da borda (Comp), para dentro da tela (Prof), a distância da borda (Folga), a sobra nas pontas (Margem),
        // o primeiro centro (Ini) e o passo entre eles
        struct Medida { public float Comp, Prof, Folga, Margem, Ini, Passo; }

        static Medida Medir(Estilo e, bool vertical, int n, float s)
        {
            switch (e)
            {
                case Estilo.Vidro:
                    return new Medida
                    {
                        Comp = (vertical ? 24 + n * 68 + (n - 1) * 12 : 24 + n * 62 + (n - 1) * 8) * s, Prof = (vertical ? 80 : 90) * s,
                        Folga = 10 * s, Margem = 8 * s, Ini = (vertical ? 44 : 43) * s, Passo = (vertical ? 80 : 70) * s,
                    };
                case Estilo.Placar:
                    return new Medida
                    {
                        Comp = (vertical ? 24 + n * 78 + (n - 1) * 12 : 26 + n * 64 + (n - 1) * 16) * s, Prof = (vertical ? 86 : 100) * s,
                        Margem = 8 * s, Ini = (vertical ? 51 : 45) * s, Passo = (vertical ? 90 : 80) * s,
                    };
                case Estilo.Orbita:
                    float R = RaioDosNumeros(n) + 43;
                    return new Medida { Comp = 2 * R * s, Prof = (R + PadOrbita) * s, Margem = 8 * s };
                default:
                    return new Medida
                    {
                        Comp = (vertical ? 36 + n * 70 + (n - 1) * 14 + 2 : 36 + n * 44 + (n - 1) * 14 + 2) * s, Prof = (vertical ? 70 : 95) * s,
                        Margem = 38.7f * s, Ini = (18 + 22) * s, Passo = (vertical ? 84 : 58) * s,
                    };
            }
        }

        // Órbita: meio disco com o centro a 9 da borda; o ícone e o número de cada fatia ficam neste raio, e o medidor a
        // 11 da beirada
        const float PadOrbita = 9;
        static float RaioDosNumeros(int n) { return n <= 5 ? new float[] { 27, 38, 55, 67, 82 }[Math.Max(1, n) - 1] : 82 + 15 * (n - 5); }
        float RaioOrbita { get { return (RaioDosNumeros(slots.Count) + 43) * s; } }
        float Fatia { get { return 180f / Math.Max(1, slots.Count); } }
        int Giro { get { return borda == Borda.Direita || borda == Borda.Cima ? -1 : 1; } }
        // De 0 (em cima; nas bordas deitadas, à esquerda) a 180 graus (embaixo, ou à direita)
        float Ang(float t) { return (Vertical ? 270 : 180) + Giro * t; }
        // Para dentro da tela
        PointF Dentro
        {
            get
            {
                switch (borda)
                {
                    case Borda.Direita: return new PointF(-1, 0);
                    case Borda.Esquerda: return new PointF(1, 0);
                    case Borda.Cima: return new PointF(0, 1);
                    default: return new PointF(0, -1);
                }
            }
        }
        // Onde o eixo do disco toca a borda da tela
        PointF PeDoDisco
        {
            get
            {
                float mx = corpo.Left + corpo.Width / 2, my = corpo.Top + corpo.Height / 2;
                switch (borda)
                {
                    case Borda.Direita: return new PointF(area.Right, my);
                    case Borda.Esquerda: return new PointF(area.Left, my);
                    case Borda.Cima: return new PointF(mx, area.Top);
                    default: return new PointF(mx, area.Bottom);
                }
            }
        }

        static PointF Ponto(PointF c, float r, float graus)
        {
            return new PointF(c.X + r * (float)Math.Cos(graus * Math.PI / 180), c.Y + r * (float)Math.Sin(graus * Math.PI / 180));
        }

        static PointF Anda(PointF p, PointF dir, float quanto) { return new PointF(p.X + dir.X * quanto, p.Y + dir.Y * quanto); }

        // Centros dos provedores e lugar do botão, com o corpo já no lugar
        void ColocarEstilo(Medida m)
        {
            centros = new PointF[slots.Count];
            float meioX = corpo.Left + corpo.Width / 2, meioY = corpo.Top + corpo.Height / 2;
            for (int i = 0; i < centros.Length; i++)
            {
                float ao = m.Ini + i * m.Passo;
                if (estilo == Estilo.Orbita) centros[i] = Ponto(Anda(PeDoDisco, Dentro, PadOrbita * s), RaioDosNumeros(slots.Count) * s, Ang((i + 0.5f) * Fatia));
                else if (Vertical) centros[i] = new PointF(meioX, corpo.Top + ao);
                else centros[i] = new PointF(corpo.Left + ao, estilo == Estilo.Vidro ? corpo.Top + 43 * s : meioY);
            }

            // O botão fica no fim da peça, 8 além dela; perto do canto da tela, onde ele não caberia, passa para o começo
            float longe = 31.3f * s, precisa = longe + (Config.Atual.Arrastavel ? 43.2f + 15 : 24) * s;
            float sobra = Vertical ? area.Bottom - corpo.Bottom : area.Right - corpo.Right, antes = Vertical ? corpo.Top - area.Top : corpo.Left - area.Left;
            ladoBotao = sobra < precisa && antes > sobra ? -1 : 1;
            float dentro = Vertical ? meioX : meioY, ponta = (Vertical ? corpo.Height : corpo.Width) / 2 + longe;
            if (estilo == Estilo.Orbita)
            {
                // Acompanha a curva do disco, com o mesmo vão
                float lado = 42 * s, raio = RaioOrbita + longe;
                var o = Anda(PeDoDisco, Dentro, PadOrbita * s + lado);
                dentro = Vertical ? o.X : o.Y;
                ponta = (float)Math.Sqrt(raio * raio - lado * lado);
            }
            orbe = Vertical ? new PointF(dentro, meioY + ladoBotao * ponta) : new PointF(meioX + ladoBotao * ponta, dentro);
            if (realce.Length != slots.Count) realce = new float[slots.Count];
        }

        RectangleF RecolhidaDoEstilo()
        {
            float z = sRec, esp, comp, folga = 0;
            int n = Math.Max(1, slots.Count);
            if (estilo == Estilo.Vidro) { esp = 18 * z; comp = (n * 17 + 3) * z; folga = 5 * s; }
            else if (estilo == Estilo.Orbita) { float rm = (n > 3 ? 25 : 21) * z; esp = rm + 4 * z; comp = 2 * rm; }
            else if (Vertical) { esp = 28 * z; comp = (n * 17 + 5) * z; }
            else { esp = 20 * z; comp = (n * 26 + 4) * z; }
            var c = new PointF(corpo.Left + corpo.Width / 2, corpo.Top + corpo.Height / 2);
            switch (borda)
            {
                case Borda.Direita: return new RectangleF(area.Right - folga - esp, c.Y - comp / 2, esp, comp);
                case Borda.Esquerda: return new RectangleF(area.Left + folga, c.Y - comp / 2, esp, comp);
                case Borda.Cima: return new RectangleF(c.X - comp / 2, area.Top + folga, comp, esp);
                default: return new RectangleF(c.X - comp / 2, area.Bottom - folga - esp, comp, esp);
            }
        }

        // Um retângulo esticado até a borda da tela: o Vidro é solto dela, e o cursor encostado na borda tem de contar
        RectangleF AteABorda(RectangleF r)
        {
            switch (borda)
            {
                case Borda.Direita: return RectangleF.FromLTRB(r.Left, r.Top, Math.Max(r.Right, area.Right), r.Bottom);
                case Borda.Esquerda: return RectangleF.FromLTRB(Math.Min(r.Left, area.Left), r.Top, r.Right, r.Bottom);
                case Borda.Cima: return RectangleF.FromLTRB(r.Left, Math.Min(r.Top, area.Top), r.Right, r.Bottom);
                default: return RectangleF.FromLTRB(r.Left, r.Top, r.Right, Math.Max(r.Bottom, area.Bottom));
            }
        }

        // Do corpo até o botão, para o cursor não cair no vão a caminho dele
        RectangleF Ponte()
        {
            float l = 26 * s;
            if (Vertical) return ladoBotao > 0 ? RectangleF.FromLTRB(orbe.X - l, corpo.Top + corpo.Height / 2, orbe.X + l, orbe.Y) : RectangleF.FromLTRB(orbe.X - l, orbe.Y, orbe.X + l, corpo.Top + corpo.Height / 2);
            return ladoBotao > 0 ? RectangleF.FromLTRB(corpo.Left + corpo.Width / 2, orbe.Y - l, orbe.X, orbe.Y + l) : RectangleF.FromLTRB(orbe.X, orbe.Y - l, corpo.Left + corpo.Width / 2, orbe.Y + l);
        }

        // ---------- transições ----------

        // O destaque do provedor e o botão entram e saem aos poucos; devolve sem mexer em nada na Cápsula
        void AvancarTransicoes()
        {
            if (estilo == Estilo.Capsula) { mexendo = false; botao = 0; return; }
            var agora = DateTime.UtcNow;
            bool aberto = dentro && expansao >= 1;
            // Parado, o relógio não roda: o primeiro quadro conta como um passo, e não como o tempo todo que passou
            double dt = mexendo ? Math.Min(1, (agora - realceEm).TotalMilliseconds / 70) : 16 / 70.0;
            realceEm = agora;
            bool falta = false;
            for (int i = 0; i < realce.Length; i++)
            {
                float alvo = aberto && !arrastando && slotCartao == i ? 1 : 0;
                realce[i] = semTransicao || Math.Abs(alvo - realce[i]) < 0.02f ? alvo : realce[i] + (alvo - realce[i]) * (float)dt;
                if (realce[i] != alvo) falta = true;
            }
            if (aberto != botaoAberto) { botaoAberto = aberto; botaoDe = botao; botaoInicio = agora; }
            double t = Math.Min(1, (agora - botaoInicio).TotalMilliseconds / 170);
            float fim = aberto ? 1 : 0;
            botao = semTransicao || t >= 1 ? fim : botaoDe + (fim - botaoDe) * (float)(1 - Math.Pow(1 - t, 3));
            mexendo = falta || botao != fim;
        }

        bool Virando { get { var agora = DateTime.UtcNow; return folhas.Values.Any(f => (agora - f.Inicio).TotalMilliseconds < f.Dura + 60); } }

        // Recolhidos, os estilos novos também contam a atividade: piscam trabalhando e pulsam esperando você
        static double BrilhoRecolhido(Atividade at)
        {
            if (at == Atividade.Aguardando) return Batida(MsDoDia());
            return at == Atividade.Trabalhando && MsDoDia() / 300 % 2 == 1 ? 0.55 : 1;
        }

        // ---------- desenho ----------

        static float Entre(float a, float b, float t) { return a + (b - a) * t; }

        // A peça em qualquer ponto entre recolhida (e = 0) e aberta (e = 1)
        void DesenharPeca(Graphics g, Paleta pal, List<Provedor> provs, float e)
        {
            var r0 = Recolhida();
            var b = new RectangleF(Entre(r0.Left, corpo.Left, e), Entre(r0.Top, corpo.Top, e), Entre(r0.Width, corpo.Width, e), Entre(r0.Height, corpo.Height, e));
            if (botao > 0) DesenharBotaoSolto(g, pal);
            if (estilo == Estilo.Vidro) DesenharVidro(g, pal, provs, b, e);
            else if (estilo == Estilo.Orbita) DesenharOrbita(g, pal, provs, r0, e);
            else DesenharPlacar(g, pal, provs, b, e);
        }

        // Áreas invisíveis que seguram o cursor: até a borda da tela, até o cartão e até o botão
        void SegurarCursor(Graphics g, bool mostrarCartao)
        {
            using (var inv = new SolidBrush(Color.FromArgb(1, 0, 0, 0)))
            {
                var ext = AteABorda(corpo);
                g.FillRectangle(inv, mostrarCartao ? RectangleF.Union(corpo, Vao(corpo)) : corpo);
                g.FillRectangle(inv, ext);
                g.FillRectangle(inv, Ponte());
                g.FillEllipse(inv, orbe.X - 28.5f * s, orbe.Y - 28.5f * s, 57 * s, 57 * s);
                if (!Config.Atual.Arrastavel) return;
                var gc = GripCentro();
                g.FillEllipse(inv, gc.X - 26.3f * s, gc.Y - 26.3f * s, 52.6f * s, 52.6f * s);
            }
        }

        // O mesmo botão da Cápsula. Sem as orelhas para escondê-lo, ele aparece com o cursor na peça, saindo dela
        void DesenharBotaoSolto(Graphics g, Paleta pal)
        {
            var est = g.Save();
            float anda = (1 - botao) * -10 * s * ladoBotao;
            g.TranslateTransform(Vertical ? 0 : anda, Vertical ? anda : 0);
            if (Config.Atual.Arrastavel) DesenharGrip(g, pal, botao);
            DesenharBotao(g, pal, botao);
            g.Restore(est);
        }

        void DesenharCorpo(Graphics g, Paleta pal, GraphicsPath forma, float e)
        {
            using (var b = new SolidBrush(pal.Pilula)) g.FillPath(b, forma);
            ContornarCorpo(g, pal, forma, e);
        }

        void ContornarCorpo(Graphics g, Paleta pal, GraphicsPath forma, float e)
        {
            using (var pen = new Pen(e <= 0.001f ? pal.BordaRecolhida : pal.Borda, 1 * s)) g.DrawPath(pen, forma);
        }

        static void Arco(Graphics g, Color cor, PointF c, float r, float ini, float varre, float esp)
        {
            if (cor.A == 0 || r <= 0) return;
            if (Math.Abs(varre) < 0.3f)
            {
                var p = Ponto(c, r, ini);
                using (var b = new SolidBrush(cor)) g.FillEllipse(b, p.X - esp / 2, p.Y - esp / 2, esp, esp);
                return;
            }
            using (var pen = new Pen(cor, esp) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, c.X - r, c.Y - r, 2 * r, 2 * r, ini, varre);
        }

        // Limite semanal: uma linha fina ao lado do medidor, contínua ou tracejada
        static void ArcoSemanal(Graphics g, Color cor, PointF c, float r, float ini, float varre, float esp)
        {
            if (Math.Abs(varre) < 0.3f) { Arco(g, cor, c, r, ini, varre, esp); return; }
            using (var pen = PenSemanal(cor, esp, true)) g.DrawArc(pen, c.X - r, c.Y - r, 2 * r, 2 * r, ini, varre);
        }

        static void Caixa(Graphics g, Color cor, float x, float y, float w, float h, float raio)
        {
            if (cor.A == 0 || w <= 0 || h <= 0) return;
            using (var p = Arredondado(new RectangleF(x, y, w, h), Math.Max(0.1f, Math.Min(raio, Math.Min(w, h) / 2))))
            using (var b = new SolidBrush(cor)) g.FillPath(b, p);
        }

        // Ícone do provedor. A API usa o mesmo desenho do Claude: a etiqueta ao lado separa os dois
        void Marca(Graphics g, Paleta pal, string id, float x, float y, float t, float tApi, float k, Color cor, float alfa)
        {
            if (id != "anthropic-api") { PintarIcone(g, id, x, y, t, cor); return; }
            t = tApi;
            float w = 19.5f * k, x0 = x - (t + 2.4f * k + w) / 2;
            PintarIcone(g, id, x0 + t / 2, y, t, cor);
            Caixa(g, cor, x0 + t + 2.4f * k, y - 5.5f * k, w, 11 * k, 3 * k);
            // A cor da caixa como ela fica por cima do preto, para o texto casar com ela
            var fundo = Paleta.Misturar(pal.Pilula, Color.FromArgb(255, cor), alfa > 0 ? cor.A / 255.0 / alfa : 1);
            TextoGdi.Numero(g, "API", null, "Segoe UI", 700, 5, 8 * k, 0, pal.Pilula, pal.Pilula, fundo, new PointF(x0 + t + 2.4f * k + w / 2, y), 0, alfa);
        }

        static void PintarIcone(Graphics g, string id, float x, float y, float t, Color cor)
        {
            using (var ic = Glifos.Caminho(id, x, y, t))
            using (var b = new SolidBrush(cor)) g.FillPath(b, ic);
        }

        Color CorDaMarca(Paleta pal, Leitura l, float alfa)
        {
            return Paleta.Alfa(l.Atividade == Atividade.Aguardando ? pal.Atencao : pal.Tinta2, (l.Esgotado || l.Velho ? 0.55 : 1) * alfa);
        }

        void Numero(Graphics g, Paleta pal, Leitura l, PointF c, float em, float emPct, float max, Color fundo, float alfa)
        {
            TextoGdi.Numero(g, l.Numero, l.Sufixo, "Segoe UI", 600, 5, em, emPct, pal.Tinta, pal.Tinta3, fundo, c, max, alfa);
        }

        // ---------- Vidro: solto da borda, um medidor aberto com o número no meio e o ícone no vão de baixo ----------

        const float IniMedidor = 130, VoltaMedidor = 280;

        void DesenharVidro(Graphics g, Paleta pal, List<Provedor> provs, RectangleF b, float e)
        {
            float z = sRec, raio = Entre(9 * z, 26 * s, e);
            int n = Math.Min(provs.Count, centros.Length);
            var est = g.Save();
            using (var p = Arredondado(b, Math.Min(raio, Math.Min(b.Width, b.Height) / 2))) { DesenharCorpo(g, pal, p, e); if (e < 1) g.SetClip(p); }   // abrindo, nada aparece fora do corpo
            if (e < 0.35f)
                for (int i = 0; i < n; i++)
                {
                    var l = Ler(provs[i]);
                    float a = (i - (n - 1) / 2f) * 17 * z;
                    var c = new PointF(b.Left + b.Width / 2 + (Vertical ? 0 : a), b.Top + b.Height / 2 + (Vertical ? a : 0));
                    double op = (1 - e / 0.35) * BrilhoRecolhido(l.Atividade) * (l.Velho ? 0.55 : 1);
                    Arco(g, Paleta.Alfa(pal.Trilho, op), c, 4.7f * z, IniMedidor, VoltaMedidor, 2.4f * z);
                    if (l.Valor > 0) Arco(g, Paleta.Alfa(pal.Tom(l.Valor), op), c, 4.7f * z, IniMedidor, VoltaMedidor * (float)Math.Min(1, l.Valor), 2.4f * z);
                }
            float alfa = e < 1 ? Math.Max(0, (e - 0.45f) / 0.55f) : 1;
            if (alfa > 0) for (int i = 0; i < n; i++) DesenharMedidor(g, pal, provs[i], i, alfa);
            g.Restore(est);
        }

        void DesenharMedidor(Graphics g, Paleta pal, Provedor p, int i, float alfa)
        {
            var l = Ler(p);
            var c = centros[i];
            float escala, giro, enche;
            Clique(p.Id, out escala, out giro, out enche);
            float r = 28 * s * escala, esp = 6 * s, op = (l.Velho ? 0.55f : 1) * alfa;
            var fundo = Paleta.Misturar(pal.Pilula, pal.Realce, realce[i]);
            if (realce[i] > 0) Caixa(g, fundo, c.X - 36 * s, c.Y - 36 * s, 72 * s, 78 * s, 20 * s);
            Arco(g, Paleta.Alfa(pal.Trilho, op), c, r, IniMedidor, VoltaMedidor, esp);
            if (l.Atividade == Atividade.Aguardando) Arco(g, Paleta.Alfa(pal.Atencao, (0.15 + Batida(MsDoDia()) * 0.6) * alfa), c, r, IniMedidor, VoltaMedidor, esp);
            float v = (float)Math.Min(1, l.Valor) * enche;
            if (v > 0) Arco(g, Paleta.Alfa(pal.Tom(l.Valor), op), c, r, IniMedidor, VoltaMedidor * v, esp);
            if (l.Atividade == Atividade.Trabalhando)
            {
                // Um risco de luz percorre o medidor, em passos, como o arco da Cápsula
                float a = MsDoDia() % 1500 / 1500f * VoltaMedidor * 1.12f;
                if (a <= VoltaMedidor) Arco(g, Paleta.Alfa(pal.Tinta, alfa), c, r, IniMedidor + a, Math.Min(26, VoltaMedidor - a), esp * 0.5f);
            }
            if (l.Semanal.HasValue)
            {
                float rs = r + (Config.Atual.AnelSemanal == AnelSemanal.Dentro ? -5.6f : 6) * s;
                ArcoSemanal(g, Paleta.Alfa(pal.Trilho, op), c, rs, IniMedidor, VoltaMedidor, 1.8f * s);
                if (l.Semanal.Value > 0) ArcoSemanal(g, Paleta.Alfa(pal.Tom(l.Semanal.Value), op), c, rs, IniMedidor, VoltaMedidor * (float)Math.Min(1, l.Semanal.Value), 1.8f * s);
            }
            int t = l.Numero.Length;
            Numero(g, pal, l, new PointF(c.X, c.Y - 1 * s), (t > 3 ? 15 : t > 2 ? 17 : 21) * s, 11 * s, 45 * s, fundo, alfa);
            Marca(g, pal, p.Id, c.X, c.Y + r + 1 * s, 18 * s, 14 * s, 0.92f * s, CorDaMarca(pal, l, alfa), alfa);
        }

        // ---------- Órbita: meio disco preso à borda, uma fatia inteira para cada provedor e o medidor na beirada ----------

        void DesenharOrbita(Graphics g, Paleta pal, List<Provedor> provs, RectangleF r0, float e)
        {
            float z = sRec, rm = (Vertical ? r0.Height : r0.Width) / 2;
            int n = Math.Min(provs.Count, centros.Length);
            float R = Entre(rm, RaioOrbita, e), pad = Entre((Vertical ? r0.Width : r0.Height) - rm, PadOrbita * s, e);
            var pe = PeDoDisco;
            var c = Anda(pe, Dentro, pad);
            var ao = Vertical ? new PointF(0, 1) : new PointF(1, 0);
            float rg = Entre(rm - 5.4f * z, RaioOrbita - 11 * s, e), basico = Entre(3.4f * z, 6 * s, e), alfa = e < 1 ? Math.Max(0, (e - 0.5f) / 0.5f) : 1;
            float vao = (float)((basico / 2 + Entre(1.7f * z, 4.6f * s, e)) / rg * 180 / Math.PI);
            using (var disco = new GraphicsPath())
            {
                disco.AddLine(Anda(pe, ao, -R), Anda(c, ao, -R));
                disco.AddArc(c.X - R, c.Y - R, 2 * R, 2 * R, Ang(0), Giro * 180);
                disco.AddLine(Anda(c, ao, R), Anda(pe, ao, R));
                disco.CloseFigure();
                using (var b = new SolidBrush(pal.Pilula)) g.FillPath(b, disco);
                for (int i = 0; i < n; i++)
                    if (realce[i] > 0)
                        using (var f = n == 1 ? (GraphicsPath)disco.Clone() : FormaDaFatia(i, n, c, pe, ao, R))
                        using (var b = new SolidBrush(Paleta.Misturar(pal.Pilula, pal.Realce, realce[i]))) g.FillPath(b, f);
                // As divisórias, e a borda por cima de tudo
                if (alfa > 0)
                    using (var pen = new Pen(Paleta.Alfa(pal.Borda, alfa), 1 * s))
                        for (int i = 1; i < n; i++) g.DrawLine(pen, Ponto(c, 14 * s, Ang(i * Fatia)), Ponto(c, rg - 7 * s, Ang(i * Fatia)));
                ContornarCorpo(g, pal, disco, e);
            }
            for (int i = 0; i < n; i++)
            {
                var p = provs[i];
                var l = Ler(p);
                float escala, giro, enche;
                Clique(p.Id, out escala, out giro, out enche);
                float esp = basico + realce[i] * 1.8f * s, ta = i * Fatia + vao, tb = (i + 1) * Fatia - vao;
                float op = (l.Velho ? 0.55f : 1) * (e <= 0.001f ? (float)BrilhoRecolhido(l.Atividade) : 1);
                // 0% embaixo e 100% em cima; nas bordas deitadas, da esquerda para a direita
                float a0 = Ang(Vertical ? tb : ta), volta = Giro * (Vertical ? ta - tb : tb - ta), v = (float)Math.Min(1, l.Valor) * enche;
                Arco(g, Paleta.Alfa(pal.Trilho, op), c, rg, a0, volta, esp);
                if (l.Atividade == Atividade.Aguardando && e > 0.001f) Arco(g, Paleta.Alfa(pal.Atencao, 0.15 + Batida(MsDoDia()) * 0.6), c, rg, a0, volta, esp);
                if (v > 0) Arco(g, Paleta.Alfa(pal.Tom(l.Valor), op), c, rg, a0, volta * v, esp);
                if (l.Atividade == Atividade.Trabalhando && e > 0.001f)
                {
                    float A = Math.Abs(volta), w = MsDoDia() % 1500 / 1500f * A * 1.12f;
                    if (w <= A) Arco(g, pal.Tinta, c, rg, a0 + Math.Sign(volta) * w, Math.Sign(volta) * Math.Min(A * 0.12f, A - w), esp * 0.5f);
                }
                if (!(alfa > 0)) continue;
                if (l.Semanal.HasValue)
                {
                    float rs = rg + (Config.Atual.AnelSemanal == AnelSemanal.Dentro ? -6 : 6.4f) * s;
                    ArcoSemanal(g, Paleta.Alfa(pal.Trilho, op * alfa), c, rs, a0, volta, 1.8f * s);
                    if (l.Semanal.Value > 0) ArcoSemanal(g, Paleta.Alfa(pal.Tom(l.Semanal.Value), op * alfa), c, rs, a0, volta * (float)Math.Min(1, l.Semanal.Value), 1.8f * s);
                }
                // Abrindo, o ícone e o número saem do centro junto com o disco
                var q = e < 1 ? Ponto(c, RaioDosNumeros(slots.Count) * s * R / RaioOrbita, Ang((i + 0.5f) * Fatia)) : centros[i];
                var fundo = Paleta.Misturar(pal.Pilula, pal.Realce, realce[i]);
                Numero(g, pal, l, new PointF(q.X, q.Y + 11.5f * s), (l.Numero.Length > 3 ? 16 : 19) * s, 11.5f * s, 46 * s, fundo, alfa);
                Marca(g, pal, p.Id, q.X, q.Y - 11.5f * s, 21 * escala * s, 15 * escala * s, 0.92f * s, CorDaMarca(pal, l, alfa), alfa);
            }
        }

        // Do centro à beirada; as das pontas vão até a borda da tela
        GraphicsPath FormaDaFatia(int i, int n, PointF c, PointF pe, PointF ao, float R)
        {
            var f = new GraphicsPath();
            var pts = new List<PointF> { c };
            if (i == 0) { pts.Add(pe); pts.Add(Anda(pe, ao, -R)); }
            pts.Add(Ponto(c, R, Ang(i * Fatia)));
            f.AddLines(pts.ToArray());
            f.AddArc(c.X - R, c.Y - R, 2 * R, 2 * R, Ang(i * Fatia), Giro * Fatia);
            if (i == n - 1) f.AddLines(new[] { Ponto(c, R, Ang(180)), Anda(pe, ao, R), pe });
            f.CloseFigure();
            return f;
        }

        // ---------- Placar: o número numa lâmina grande que vira quando o valor muda, e o nível numa barra embaixo ----------

        void DesenharPlacar(Graphics g, Paleta pal, List<Provedor> provs, RectangleF b, float e)
        {
            float z = sRec;
            int n = Math.Min(provs.Count, centros.Length);
            var est = g.Save();
            using (var p = RetanguloInterno(b, Math.Min(Entre(6 * z, 22 * s, e), Math.Min(b.Width, b.Height) / 2))) { DesenharCorpo(g, pal, p, e); if (e < 1) g.SetClip(p); }
            if (e < 0.35f)
                for (int i = 0; i < n; i++)
                {
                    var l = Ler(provs[i]);
                    float a = (i - (n - 1) / 2f) * (Vertical ? 17 : 26) * z;
                    var c = new PointF(b.Left + b.Width / 2 + (Vertical ? 0 : a), b.Top + b.Height / 2 + (Vertical ? a : 0));
                    // Número piscando não se lê: trabalhando ele fica parado, e só pulsa esperando você
                    double op = (1 - e / 0.35) * (l.Atividade == Atividade.Aguardando ? BrilhoRecolhido(l.Atividade) : 1) * (l.Velho ? 0.55 : 1);
                    string t = l.Mede && l.Valor > 0 && l.Valor < 0.01 ? "<1" : l.Numero.TrimStart('~');
                    var r = Quadro(c.X - 11.5f * z, c.Y - 7.25f * z, 23 * z, 14.5f * z);
                    var face = Lamina(pal, t, r.Width, r.Height, 3.5f * z, (t.Length > 2 ? 10 : 11) * z, 0, l.Mede ? pal.Tom(l.Valor) : pal.Tinta3, null);
                    Meia(g, face, r, true, 1, 0, (float)op); Meia(g, face, r, false, 1, 0, (float)op);
                    using (var corte = new SolidBrush(Paleta.Alfa(pal.Corte, op))) g.FillRectangle(corte, r.X, r.Y + r.Height / 2f - 0.3f * s, r.Width, 0.6f * s);
                }
            float alfa = e < 1 ? Math.Max(0, (e - 0.45f) / 0.55f) : 1;
            if (alfa > 0) for (int i = 0; i < n; i++) DesenharContador(g, pal, provs[i], i, alfa);
            g.Restore(est);
        }

        void DesenharContador(Graphics g, Paleta pal, Provedor p, int i, float alfa)
        {
            var l = Ler(p);
            var c = centros[i];
            float y = c.Y - 39 * s, op = (l.Velho ? 0.55f : 1) * alfa;
            var fundo = Paleta.Misturar(pal.Pilula, pal.Realce, realce[i]);
            if (realce[i] > 0) Caixa(g, fundo, c.X - 38 * s, c.Y - 44 * s, 76 * s, 88 * s, 16 * s);
            Marca(g, pal, p.Id, c.X, y + 10.5f * s, 21 * s, 17 * s, 1 * s, CorDaMarca(pal, l, alfa), alfa);

            // A lâmina, no pixel inteiro e com altura par: as duas metades iguais e o número nítido
            var r = Quadro(c.X - 32 * s, y + 26 * s, 64 * s, 41 * s);
            string de; double k;
            string texto = Virar(p.Id, NumeroDoClique(p, l), out de, out k);
            Func<string, Bitmap> face = t => Lamina(pal, t, r.Width, r.Height, 9 * s, 33 * s, 12.5f * s, pal.Tinta, l.Sufixo);
            if (k >= 1) { Meia(g, face(texto), r, true, 1, 0, alfa); Meia(g, face(texto), r, false, 1, 0, alfa); }
            else
            {
                // A metade de cima antiga cai até a dobra; depois a nova assenta embaixo
                Meia(g, face(texto), r, true, 1, k < 0.5 ? 0.3 * (1 - 2 * k) : 0, alfa);
                Meia(g, face(de), r, false, 1, k > 0.5 ? 0.35 * (2 * k - 1) : 0, alfa);
                if (k < 0.5) Meia(g, face(de), r, true, 1 - 2 * k, 0.7 * k, alfa);
                else Meia(g, face(texto), r, false, 2 * k - 1, 0.6 * (1 - k), alfa);
            }
            float meio = r.Y + r.Height / 2f;
            using (var corte = new SolidBrush(Paleta.Alfa(pal.Corte, alfa))) g.FillRectangle(corte, r.X, meio - 0.45f * s, r.Width, 0.9f * s);
            foreach (float px in new[] { r.X, r.Right - 2.4f * s }) Caixa(g, Paleta.Alfa(fundo, alfa), px, meio - 3.6f * s, 2.4f * s, 7.2f * s, 1 * s);

            // O nível
            float x = r.X, w = r.Width, by = r.Bottom + 6 * s, h = 5 * s, v = (float)Math.Min(1, l.Valor);
            Caixa(g, Paleta.Alfa(pal.Trilho, op), x, by, w, h, h / 2);
            if (l.Atividade == Atividade.Aguardando) Caixa(g, Paleta.Alfa(pal.Atencao, (0.15 + Batida(MsDoDia()) * 0.6) * alfa), x, by, w, h, h / 2);
            if (v > 0) Caixa(g, Paleta.Alfa(pal.Tom(l.Valor), op), x, by, Math.Max(h, w * v), h, h / 2);
            if (l.Atividade == Atividade.Trabalhando)
            {
                float lar = 16 * s, a = Entre(-lar, w, MsDoDia() % 1300 / 1300f);
                Caixa(g, Paleta.Alfa(pal.Tinta, alfa), x + Math.Max(0, a), by + 1.2f * s, Math.Min(lar, Math.Min(w - a, lar + a)), h - 2.4f * s, h / 2);
            }
            if (l.Semanal.HasValue)
            {
                // Dentro: no pé da lâmina; fora: embaixo da barra
                bool dentroDela = Config.Atual.AnelSemanal == AnelSemanal.Dentro;
                float esp = 1.8f * s, ys = (dentroDela ? r.Bottom - 4.6f * s : by + 7.6f * s) + esp / 2, x0 = x + (dentroDela ? 8 : 0) * s + esp / 2, larg = w - (dentroDela ? 16 : 0) * s - esp;
                using (var pen = PenSemanal(Paleta.Alfa(pal.Trilho, op), esp, true)) g.DrawLine(pen, x0, ys, x0 + larg, ys);
                float vs = (float)Math.Min(1, l.Semanal.Value);
                if (vs > 0) using (var pen = PenSemanal(Paleta.Alfa(pal.Tom(vs), op), esp, true)) g.DrawLine(pen, x0, ys, x0 + Math.Max(0.1f, larg * vs), ys);
            }
        }

        static Rectangle Quadro(float x, float y, float w, float h)
        {
            return new Rectangle((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), Math.Max(2, 2 * (int)Math.Round(h / 2)));
        }

        // Clicou para atualizar: a lâmina conta de zero até o valor
        string NumeroDoClique(Provedor p, Leitura l)
        {
            DateTime t0;
            if (!l.Mede || !girando.TryGetValue(p.Id, out t0)) return l.Numero;
            double ms = (DateTime.UtcNow - t0).TotalMilliseconds;
            if (ms > 950) { girando.Remove(p.Id); return l.Numero; }
            if (ms >= 600) return l.Numero;
            string t = Texto.Pct(Math.Floor(ms / 120) / 5 * Math.Min(1, l.Valor), l.Estimado);
            return t.Substring(0, t.Length - 1);
        }

        // O texto da lâmina e, no meio de uma virada, o que ela mostrava antes e quanto já virou. Uma virada termina antes
        // de a próxima começar
        string Virar(string id, string texto, out string de, out double k)
        {
            Folha f;
            var agora = DateTime.UtcNow;
            if (semTransicao || expansao < 1) { folhas.Remove(id); de = texto; k = 1; return texto; }
            if (!folhas.TryGetValue(id, out f)) folhas[id] = f = new Folha { De = texto, Texto = texto, Inicio = DateTime.MinValue };
            if (texto != f.Texto && (agora - f.Inicio).TotalMilliseconds >= f.Dura)
            {
                f.De = f.Texto; f.Texto = texto; f.Inicio = agora;
                f.Dura = girando.ContainsKey(id) ? 115 : 300;
            }
            de = f.De;
            k = f.Dura > 0 ? Math.Min(1, (agora - f.Inicio).TotalMilliseconds / f.Dura) : 1;
            return f.Texto;
        }

        // A face da lâmina pronta, com o número: metade de cima mais clara, metade de baixo mais escura. Fica guardada,
        // porque a virada a desenha achatada a cada quadro
        Bitmap Lamina(Paleta pal, string texto, int w, int h, float raio, float em, float emPct, Color tinta, string sufixo)
        {
            string chave = texto + "|" + sufixo + "|" + w + "x" + h + "|" + em + "|" + tinta.ToArgb() + "|" + pal.Miolo.ToArgb() + "|" + DWrite.Assinatura;
            Bitmap bmp;
            if (laminas.TryGetValue(chave, out bmp)) return bmp;
            if (laminas.Count >= 64) SoltarLaminas();
            em *= texto.Length > 3 ? 0.74f : texto.Length > 2 && sufixo != null ? 0.9f : 1;
            bmp = new Bitmap(Math.Max(1, w), h, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(bmp))
            using (var forma = Arredondado(new RectangleF(0, 0, w, h), raio))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                for (int m = 0; m < 2; m++)
                {
                    var cor = m == 0 ? pal.Miolo : pal.Lamina;
                    g.SetClip(new Rectangle(0, m * h / 2, w, h / 2));
                    using (var b = new SolidBrush(cor)) g.FillPath(b, forma);
                    TextoGdi.Numero(g, texto, sufixo, "Bahnschrift", 600, 4, em, emPct, tinta, pal.Tinta3, cor, new PointF(w / 2f, h / 2f), w - (sufixo != null ? 10 * s : 3 * sRec), 1, false);
                }
                g.ResetClip();
                using (var borda = Arredondado(new RectangleF(0.5f * s, 0.5f * s, w - s, h - s), raio))
                using (var pen = new Pen(pal.Borda, 1 * s)) g.DrawPath(pen, borda);
            }
            laminas[chave] = bmp;
            return bmp;
        }

        void SoltarLaminas()
        {
            foreach (var b in laminas.Values) b.Dispose();
            laminas.Clear();
        }

        // Metade de uma lâmina, achatada contra a dobra (esc) e escurecida (sombra)
        static void Meia(Graphics g, Bitmap face, Rectangle r, bool cima, double esc, double sombra, float alfa)
        {
            int m = r.Height / 2;
            float alt = (float)(m * esc);
            if (alt < 0.4f || alfa <= 0.01f) return;
            var im = g.InterpolationMode; var pom = g.PixelOffsetMode;
            bool inteira = esc >= 1;
            g.InterpolationMode = inteira ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using (var ia = new ImageAttributes())
            {
                float luz = (float)(1 - sombra);
                ia.SetColorMatrix(new ColorMatrix { Matrix00 = luz, Matrix11 = luz, Matrix22 = luz, Matrix33 = alfa });
                ia.SetWrapMode(WrapMode.TileFlipXY);
                float y = cima ? r.Y + m - alt : r.Y + m;
                g.DrawImage(face, new[] { new PointF(r.X, y), new PointF(r.Right, y), new PointF(r.X, y + alt) }, new RectangleF(0, cima ? 0 : m, r.Width, m), GraphicsUnit.Pixel, ia);
            }
            g.InterpolationMode = im; g.PixelOffsetMode = pom;
        }

        // ---------- cursor ----------

        int SlotDoEstilo(PointF p)
        {
            var c = AteABorda(corpo);
            if (p.X < c.Left - 2 || p.X > c.Right + 2 || p.Y < c.Top - 2 || p.Y > c.Bottom + 2) return -1;
            if (estilo == Estilo.Orbita) return FatiaEm(p);
            float desce = estilo == Estilo.Vidro && Vertical ? 3 * s : 0;
            float alcance = (estilo == Estilo.Vidro ? (Vertical ? 40 : 35) : (Vertical ? 45 : 40)) * s;
            for (int i = 0; i < centros.Length; i++)
                if (Math.Abs(Vertical ? p.Y - centros[i].Y - desce : p.X - centros[i].X) <= alcance) return i;
            return -1;
        }

        // Do cursor ao centro do disco: quanto para dentro da tela e quanto ao longo da borda
        void NoDisco(PointF p, out float dentroDela, out float aoLongo)
        {
            var c = Anda(PeDoDisco, Dentro, PadOrbita * s);
            float dx = p.X - c.X, dy = p.Y - c.Y;
            dentroDela = dx * Dentro.X + dy * Dentro.Y;
            aoLongo = Vertical ? dy : dx;
        }

        // A fatia inteira é do provedor, do centro à beirada
        int FatiaEm(PointF p)
        {
            float u, v;
            NoDisco(p, out u, out v);
            u = Math.Max(0, u);
            float R = RaioOrbita + 3;
            if (u * u + v * v > R * R || centros.Length == 0) return -1;
            return Math.Min(centros.Length - 1, (int)(Math.Atan2(u, -v) * 180 / Math.PI / Fatia));
        }

        // Na Órbita a troca de provedor é na hora. A exceção é o caminho até o cartão, que cruza a beirada de outra fatia:
        // indo para dentro da tela, ela espera o cursor parar
        bool AdiarTroca(PointF p, int slot)
        {
            var antes = ultimoMouse;
            ultimoMouse = p;
            trocaDepois.Stop();
            if (estilo != Estilo.Orbita || slotCartao < 0 || slot < 0 || slot == slotCartao) return false;
            float u, v;
            NoDisco(p, out u, out v);
            float limite = (RaioDosNumeros(slots.Count) + 6) * s;
            float vai = (p.X - antes.X) * Dentro.X + (p.Y - antes.Y) * Dentro.Y, aoLado = Math.Abs(Vertical ? p.Y - antes.Y : p.X - antes.X);
            if (u * u + v * v <= limite * limite || vai <= 0 || vai < aoLado * 0.8f) return false;
            slotDepois = slot;
            trocaDepois.Start();
            return true;
        }

        void TrocarAgora()
        {
            trocaDepois.Stop();
            if (!dentro || slotCartao < 0 || slotDepois < 0 || slotDepois >= slots.Count) return;
            slotCartao = slotDepois;
            Renderizar();
        }

        // ---------- amostra para a aba Aparência ----------

        // Um estilo em tamanho pequeno, com leituras de exemplo, preso à direita de um quadro w × h de fundo transparente
        public static Bitmap Miniatura(Estilo e, int w, int h, float escala)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var n = new NotchJanela())
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                n.semTransicao = true;
                n.area = n.monitor = new Rectangle(0, 0, w, h);
                n.estilo = e; n.borda = Borda.Direita;
                n.s = n.sCartao = n.sRec = escala;
                n.slots = new List<string> { "claude", "codex" };
                n.Montar(0.5f);
                n.expansao = 1;
                n.DesenharAberto(g, Paleta.Atual, new List<Provedor> { Exemplo("claude", 0.51, 0.25), Exemplo("codex", 1, 0.74) }, false);
            }
            return bmp;
        }

        static Provedor Exemplo(string id, double usado, double semana)
        {
            var p = new Provedor { Id = id, Nome = id, Confirmado = DateTime.UtcNow };
            p.Janelas.Add(new Janela { Id = "session", Rotulo = "", Usado = usado, Minutos = 300 });
            p.Janelas.Add(new Janela { Id = "weekly", Rotulo = "", Usado = semana, Minutos = 10080, Semanal = true });
            return p;
        }
    }
}
