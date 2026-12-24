using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Pulso
{
    // A "Página no navegador" das três abas dos Relatórios (pedido do dono, 10/12/2026: em vez da foto da janela, os
    // gráficos desenhados na própria página, bonitos na tela e ao salvar em PDF). Os mesmos blocos da janela viram HTML e
    // SVG na folha clara do Relatorio.Pagina; com a janela no tema escuro, as cores trocam pelas do tema claro. Cada
    // gráfico leva embaixo os números dele, recolhidos: aberto, o quadro também sai na impressão
    partial class Configuracoes
    {
        // As frases que falam do clique só valem na janela
        static readonly string[] SoNaJanela = { "Clique num dia para ver as horas dele.", "Clique num dia para abrir.", "Clique numa coluna para abrir o período." };

        string PaginaDosBlocos(string tipo, string titulo, string filtros, IEnumerable<Bloco> blocos, string apendice, params string[] notas)
        {
            var f = new Folha(this);
            foreach (var b in blocos) f.Adicionar(b);
            if (apendice != null) f.Html.Append(apendice);
            return Relatorio.Pagina(tipo, titulo, filtros, f.Html.ToString(), notas, f.Acento);
        }

        // Quadro recolhido no fim da página: o título é o que abre
        static string Apendice(string titulo, string conteudo)
        {
            return "<details class=\"apendice\"><summary>" + Relatorio.E(titulo) + "</summary>" + conteudo + "</details>";
        }

        sealed class Folha
        {
            const float W = 672;   // a largura útil da A4 (210 mm menos 2 × 16 mm) em px: o viewBox dos gráficos
            const string Vazio = "#f1f1f4";
            readonly Dictionary<int, string> trocas = new Dictionary<int, string>();
            readonly Color acento;
            public readonly StringBuilder Html = new StringBuilder();
            public readonly string Acento;

            public Folha(Configuracoes j)
            {
                acento = DestaqueDoWindows(4) ?? Paleta.Hex("#0a7aff");
                Acento = Hex(acento);
                if (!j.Escuro) return;
                for (int i = 0; i < CategoriasEscuro.Length; i++) trocas[Paleta.Hex(CategoriasEscuro[i]).ToArgb()] = CategoriasClaro[i];
                trocas[CorOutros(true).ToArgb()] = Hex(CorOutros(false));
                foreach (var p in Consumo.Provedores) trocas[CorProvedor(p, true).ToArgb()] = Hex(CorProvedor(p, false));
                trocas[j.c.Accent.ToArgb()] = Acento;
            }

            static string Hex(Color c) { return "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2"); }
            string Cor(Color c) { string s; return trocas.TryGetValue(c.ToArgb(), out s) ? s : Hex(c); }
            static string F(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
            static string E(string s) { return Relatorio.E(s); }
            static string Dica(IEnumerable<string> linhas) { return " data-dica=\"" + E(string.Join("\n", linhas)) + "\""; }

            // Intensidade como no mapa da janela: um tom só do destaque, do branco até 70%; a raiz deixa os fracos visíveis
            string Calor(long v, long max)
            {
                double t = Math.Sqrt(Math.Max(0, Math.Min(1, (double)v / Math.Max(1, max))));
                return Hex(Sobre(Paleta.Alfa(acento, 0.12 + 0.58 * t), Color.White));
            }

            static string SemClique(string texto)
            {
                if (texto == null) return null;
                foreach (var f in SoNaJanela) texto = texto.Replace(f.T(), "");
                texto = texto.Trim();
                return texto.Length == 0 ? null : texto;
            }

            // Uma seção por bloco: o título, a explicação embaixo dele (na janela ela fica no "?"), as linhas e os números
            public void Adicionar(Bloco b)
            {
                int inicio = Html.Length;
                var linhas = b.Linhas.Where(l => l != null).ToList();
                // Lista comprida pode continuar na página seguinte (cada linha inteira); o resto vai inteiro para a próxima
                Html.Append(linhas.Count > 5 ? "<section class=\"bloco longo\">" : "<section class=\"bloco\">");
                if (b.Secao != null) Html.Append("<h2>").Append(E(b.Secao)).Append("</h2>");
                string ajuda = SemClique(b.Ajuda);
                if (ajuda != null) Html.Append("<p class=\"ajuda\">").Append(E(ajuda)).Append("</p>");
                int corpo = Html.Length;
                var numeros = new StringBuilder();
                foreach (var l in linhas) Desenhar(l, numeros);
                if (Html.Length == corpo) { Html.Length = inicio; return; }
                if (numeros.Length > 0) Html.Append("<details class=\"dados\"><summary>").Append(E("Ver os números".T())).Append("</summary>").Append(numeros).Append("</details>");
                Html.Append("</section>");
            }

            void Desenhar(Linha l, StringBuilder numeros)
            {
                var n = l as Numeros; if (n != null) { Cifras(n); return; }
                var fa = l as Fatia; if (fa != null) { Barra(fa); return; }
                var g = l as Grafico; if (g != null) { Colunas(g, numeros); return; }
                var cv = l as Curvas; if (cv != null) { Linhas(cv, numeros); return; }
                var m = l as Mapa; if (m != null) { MapaDeCalor(m, numeros); return; }
                var r = l as Rosca; if (r != null) { Anel(r); return; }
                var cmp = l as Comparacao; if (cmp != null) { Duplas(cmp, numeros); return; }
                var lp = l as LegendaDePeriodos; if (lp != null) { Periodos(lp); return; }
                var lc = l as LegendaCores; if (lc != null) { Chaves(lc.Series.Select(s => new KeyValuePair<string, Color>(s.Nome, s.Cor)), false, "solta"); return; }
                var le = l as Legenda;
                if (le != null && !le.ViraDica) Html.Append("<p class=\"legenda\">").Append(E(le.Texto)).Append("</p>");
            }

            // ---------- números e listas ----------
            void Cifras(Numeros n)
            {
                Html.Append("<div class=\"cifras\">");
                foreach (var it in n.Itens) Relatorio.Cifra(Html, it.Key, it.Value);
                Html.Append("</div>");
            }

            // Nome e porcentagem (ou o valor), a barra da fatia nas cores de cada parte e o detalhe embaixo
            void Barra(Fatia f)
            {
                string direita = f.Valor ?? (f.Parte * 100).ToString(f.Parte < 0.001 && f.Parte > 0 ? "0.##" : "0.0", Idioma.Cultura) + "%";
                Html.Append("<div class=\"fatia\"><div class=\"lado\"><span class=\"nome\">");
                string trilha = f.Glifo != null ? Glifos.Trilha(f.Glifo) : null;
                if (trilha != null) Html.Append("<svg class=\"glifo\" viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path fill-rule=\"evenodd\" d=\"").Append(trilha).Append("\"/></svg>");
                Html.Append(E(f.Nome)).Append("</span><span class=\"valor\">").Append(E(direita)).Append("</span></div><div class=\"trilho\">");
                if (f.Parte > 0 && f.Segmentos != null && f.Segmentos.Count > 0)
                {
                    Html.Append("<div class=\"cheio\" style=\"width:").Append(F(Math.Min(1, f.Parte) * 100)).Append("%\">");
                    foreach (var s in f.Segmentos) Html.Append("<i style=\"flex-grow:").Append(F(1000 * s.Value / f.Parte)).Append(";background:").Append(Cor(s.Key)).Append("\"></i>");
                    Html.Append("</div>");
                }
                Html.Append("</div>");
                if (!string.IsNullOrEmpty(f.Detalhe)) Html.Append("<div class=\"detalhe\">").Append(E(f.Detalhe)).Append("</div>");
                Html.Append("</div>");
            }

            // Cada série contra o período anterior: a barra grossa na cor dela é o escolhido; a fina cinza, o anterior
            void Duplas(Comparacao cmp, StringBuilder numeros)
            {
                long max = Math.Max(1, Math.Max(cmp.Agora.DefaultIfEmpty(0).Max(), cmp.Antes.DefaultIfEmpty(0).Max()));
                var ordem = cmp.Ordem();
                Html.Append("<div class=\"cmp\">");
                foreach (int i in ordem)
                {
                    var s = cmp.Series[i];
                    Html.Append("<div class=\"cmp-linha\"").Append(Dica(new[] { s.Nome, cmp.NomeAgora + ": " + "{0} tokens".T(Relatorio.Compacto(cmp.Agora[i])), cmp.NomeAntes + ": " + "{0} tokens".T(Relatorio.Compacto(cmp.Antes[i])) }))
                        .Append("><div class=\"lado\"><span class=\"nome\"><i class=\"sw\" style=\"background:").Append(Cor(s.Cor)).Append("\"></i>").Append(E(s.Nome))
                        .Append("</span><span class=\"valor\">").Append(E(Relatorio.Compacto(cmp.Agora[i]) + " · " + Variacao(cmp.Agora[i], cmp.Antes[i]))).Append("</span></div><div class=\"duas\">");
                    if (cmp.Agora[i] > 0) Html.Append("<i class=\"agora\" style=\"width:").Append(F(100.0 * cmp.Agora[i] / max)).Append("%;background:").Append(Cor(s.Cor)).Append("\"></i>");
                    else Html.Append("<i class=\"agora vazia\"></i>");
                    if (cmp.Antes[i] > 0) Html.Append("<i class=\"antes\" style=\"width:").Append(F(100.0 * cmp.Antes[i] / max)).Append("%\"></i>");
                    Html.Append("</div></div>");
                }
                Html.Append("</div>");
                Func<long, string> exato = v => v == 0 ? "–" : v.ToString("N0", Idioma.Cultura);
                numeros.Append(Tabela(new[] { cmp.NomeAgora, cmp.NomeAntes, "Variação".T() },
                    ordem.Select(i => Par(cmp.Series[i].Nome, new[] { exato(cmp.Agora[i]), exato(cmp.Antes[i]), Variacao(cmp.Agora[i], cmp.Antes[i]) }))));
            }

            // Rosca da participação (2 px de fresta entre as fatias) com a lista ao lado: nome, porcentagem e tokens
            void Anel(Rosca r)
            {
                long total = r.Valores.Sum();
                if (total <= 0) return;
                var ordem = Enumerable.Range(0, r.Series.Count).Where(i => r.Valores[i] > 0)
                    .OrderBy(i => r.Series[i].Chave == null ? 1 : 0).ThenByDescending(i => r.Valores[i]).ToList();
                const double c = 75, fora = 70, dentro = 46;
                Func<double, double, string> ponto = (raio, a) => F(c + raio * Math.Cos(a)) + " " + F(c + raio * Math.Sin(a));
                Html.Append("<div class=\"rosca\"><svg class=\"fig\" viewBox=\"0 0 150 150\" role=\"img\" aria-label=\"").Append(E("Participação".T())).Append("\">");
                double ang = -Math.PI / 2;
                var bordas = new List<double>();
                foreach (int i in ordem)
                {
                    var dica = Dica(new[] { r.Series[i].Nome, Pct(r.Valores[i], total) + " · " + "{0} tokens".T(Relatorio.Compacto(r.Valores[i])) });
                    if (ordem.Count == 1)
                    {
                        Html.Append("<circle cx=\"75\" cy=\"75\" r=\"").Append(F((fora + dentro) / 2)).Append("\" fill=\"none\" stroke=\"").Append(Cor(r.Series[i].Cor))
                            .Append("\" stroke-width=\"").Append(F(fora - dentro)).Append("\"").Append(dica).Append("/>");
                        break;
                    }
                    double varre = 2 * Math.PI * r.Valores[i] / total, fim = ang + varre;
                    string grande = varre > Math.PI ? "1" : "0";
                    Html.Append("<path d=\"M").Append(ponto(fora, ang)).Append("A").Append(F(fora)).Append(' ').Append(F(fora)).Append(" 0 ").Append(grande).Append(" 1 ").Append(ponto(fora, fim))
                        .Append("L").Append(ponto(dentro, fim)).Append("A").Append(F(dentro)).Append(' ').Append(F(dentro)).Append(" 0 ").Append(grande).Append(" 0 ").Append(ponto(dentro, ang))
                        .Append("Z\" fill=\"").Append(Cor(r.Series[i].Cor)).Append("\"").Append(dica).Append("/>");
                    bordas.Add(ang);
                    ang = fim;
                }
                foreach (var a in bordas)
                    Html.Append("<line x1=\"").Append(F(c + (dentro - 1) * Math.Cos(a))).Append("\" y1=\"").Append(F(c + (dentro - 1) * Math.Sin(a))).Append("\" x2=\"").Append(F(c + (fora + 1) * Math.Cos(a)))
                        .Append("\" y2=\"").Append(F(c + (fora + 1) * Math.Sin(a))).Append("\" stroke=\"#fff\" stroke-width=\"2\"/>");
                Html.Append("<text class=\"total\" x=\"75\" y=\"77\" text-anchor=\"middle\">").Append(E(Relatorio.Compacto(total))).Append("</text>")
                    .Append("<text x=\"75\" y=\"94\" text-anchor=\"middle\">").Append(E("tokens".T())).Append("</text></svg><ul>");
                foreach (int i in ordem)
                    Html.Append("<li><i class=\"sw\" style=\"background:").Append(Cor(r.Series[i].Cor)).Append("\"></i><span class=\"nome\">").Append(E(r.Series[i].Nome))
                        .Append("</span><span class=\"valor\">").Append(E(Pct(r.Valores[i], total) + " · " + Relatorio.Compacto(r.Valores[i]))).Append("</span></li>");
                Html.Append("</ul></div>");
            }

            // ---------- legendas ----------
            // A linha de cima de um gráfico: o resumo à esquerda e, à direita, as cores ou a escala
            void Topo(string legenda, IEnumerable<KeyValuePair<string, Color>> cores, string direita)
            {
                Html.Append("<div class=\"fig-topo\"><span>").Append(E(legenda ?? "")).Append("</span>");
                if (cores != null) Chaves(cores, false, null);
                if (direita != null) Html.Append(direita);
                Html.Append("</div>");
            }

            // A cor de cada série: quadradinho para barras e colunas, traço para linhas
            void Chaves(IEnumerable<KeyValuePair<string, Color>> itens, bool traco, string classe)
            {
                Html.Append("<span class=\"chaves").Append(classe != null ? " " + classe : "").Append("\">");
                foreach (var it in itens)
                    Html.Append("<span class=\"chave\"><i class=\"").Append(traco ? "tr" : "sw").Append("\" style=\"background:").Append(Cor(it.Value)).Append("\"></i>").Append(E(it.Key)).Append("</span>");
                Html.Append("</span>");
            }

            void Periodos(LegendaDePeriodos lp)
            {
                var cores = lp.Cores.Count > 0 ? lp.Cores.Select(Cor).ToList() : new List<string> { Acento };
                string grossa = cores.Count == 1 ? cores[0] : "linear-gradient(90deg," + string.Join(",", cores) + ")";
                Html.Append("<span class=\"chaves solta\"><span class=\"chave\"><i class=\"amostra grossa\" style=\"background:").Append(grossa).Append("\"></i>")
                    .Append(E("Escolhido".T())).Append(" <b>").Append(E(lp.Agora)).Append("</b></span><span class=\"chave\"><i class=\"amostra fina\"></i>")
                    .Append(E("Anterior".T())).Append(" <b>").Append(E(lp.Antes)).Append("</b></span></span>");
            }

            // ---------- gráficos em SVG ----------
            // Grade em fio no zero, na metade e no teto, com o valor à esquerda; devolve onde o desenho começa (x0)
            float Grade(float x1, float topo, float plot, double teto, Func<long, string> rotulo)
            {
                var textos = new[] { 2, 1, 0 }.Select(k => rotulo((long)Math.Round(teto * k / 2))).ToArray();
                float x0 = Math.Max(34, 12 + 6.2f * textos.Max(t => t.Length));
                for (int k = 2; k >= 0; k--)
                {
                    float y = topo + plot - plot * k / 2f;
                    Html.Append("<line class=\"").Append(k == 0 ? "base" : "grade").Append("\" x1=\"").Append(F(x0)).Append("\" x2=\"").Append(F(x1)).Append("\" y1=\"").Append(F(y)).Append("\" y2=\"").Append(F(y)).Append("\"/>")
                        .Append("<text x=\"").Append(F(x0 - 8)).Append("\" y=\"").Append(F(y + 4)).Append("\" text-anchor=\"end\">").Append(E(textos[2 - k])).Append("</text>");
                }
                return x0;
            }

            void Rotulo(string texto, float x, float y, string ancora, bool destaque)
            {
                if (texto == null) return;
                Html.Append("<text x=\"").Append(F(x)).Append("\" y=\"").Append(F(y)).Append("\" text-anchor=\"").Append(ancora).Append("\"").Append(destaque ? " class=\"hoje\"" : "").Append(">").Append(E(texto)).Append("</text>");
            }

            // Colunas empilhadas por série (dias, horas ou os últimos períodos): 2 px de fresta entre as partes e o topo
            // arredondado; o cursor numa coluna mostra os números dela
            void Colunas(Grafico g, StringBuilder numeros)
            {
                int n = g.Valores.Count, ns = g.Series.Count;
                Func<long, string> curto = v => g.Formato != null ? g.Formato(v) : Relatorio.Compacto(v);
                Func<long, string> quanto = v => g.Formato != null ? g.Formato(v) : "{0} tokens".T(Relatorio.Compacto(v));
                long maior = n == 0 ? 0 : g.Valores.Max(v => v.Sum());
                string legenda = "Nada registrado neste período.".T();
                if (maior > 0)
                {
                    string pico = g.Nomes[g.Valores.FindIndex(v => v.Sum() == maior)];
                    legenda = g.Formato != null ? "Pico: {0}, {1}".T(pico, g.Formato(maior)) : "Pico: {0}, {1} tokens".T(pico, Relatorio.Compacto(maior));
                }
                Topo(legenda, ns > 1 && g.LegendaNoTopo ? g.Series.Select(s => new KeyValuePair<string, Color>(s.Nome, s.Cor)) : null, null);

                const float topo = 6, plot = 150, base_ = topo + plot, alto = base_ + 22;
                double teto = Curvas.Teto(maior);
                Html.Append("<svg class=\"fig\" viewBox=\"0 0 ").Append(F(W)).Append(' ').Append(F(alto)).Append("\" role=\"img\">");
                // Sem nada no período, só os fios: os três valores do eixo seriam o mesmo zero
                float x0 = Grade(W, topo, plot, teto, maior > 0 ? curto : v => "");
                float vaga = (W - x0) / Math.Max(1, n), larg = Math.Max(2, Math.Min(vaga * g.Ocupacao, 24));
                for (int i = 0; i < n; i++)
                {
                    var v = g.Valores[i];
                    long soma = v.Sum();
                    float cx = x0 + vaga * (i + 0.5f), x = cx - larg / 2;
                    var dica = new List<string> { g.Nomes[i], soma > 0 ? quanto(soma) : "sem uso".T() };
                    if (v.Count(p => p > 0) > 1) for (int p = 0; p < ns; p++) if (v[p] > 0) dica.Add(g.Series[p].Nome + ": " + curto(v[p]));
                    Html.Append("<g class=\"col\"").Append(Dica(dica)).Append("><rect class=\"alvo\" x=\"").Append(F(x0 + vaga * i)).Append("\" y=\"0\" width=\"").Append(F(vaga)).Append("\" height=\"").Append(F(alto)).Append("\"/>");
                    if (soma > 0)
                    {
                        float alt = (float)Math.Max(2, plot * soma / teto), yb = base_;
                        int ultima = Array.FindLastIndex(v, p => p > 0);
                        for (int p = 0; p < ns; p++)
                        {
                            if (v[p] <= 0) continue;
                            float hp = alt * v[p] / soma, y = yb - hp;
                            if (p == ultima)
                            {
                                float r = Math.Min(4, Math.Min(larg / 2, hp));
                                Html.Append("<path d=\"M").Append(F(x)).Append(' ').Append(F(yb)).Append("V").Append(F(y + r)).Append("A").Append(F(r)).Append(' ').Append(F(r)).Append(" 0 0 1 ").Append(F(x + r)).Append(' ').Append(F(y))
                                    .Append("H").Append(F(x + larg - r)).Append("A").Append(F(r)).Append(' ').Append(F(r)).Append(" 0 0 1 ").Append(F(x + larg)).Append(' ').Append(F(y + r)).Append("V").Append(F(yb))
                                    .Append("Z\" fill=\"").Append(Cor(g.Series[p].Cor)).Append("\"/>");
                            }
                            else
                            {
                                float fresta = hp > 3 ? 2 : hp * 0.4f;
                                Html.Append("<rect x=\"").Append(F(x)).Append("\" y=\"").Append(F(y + fresta)).Append("\" width=\"").Append(F(larg)).Append("\" height=\"").Append(F(hp - fresta))
                                    .Append("\" fill=\"").Append(Cor(g.Series[p].Cor)).Append("\"/>");
                            }
                            yb = y;
                        }
                    }
                    Html.Append("</g>");
                    Rotulo(g.Rotulos[i], cx, base_ + 16, "middle", i == g.Destaque);
                }
                Html.Append("</svg>");

                Func<long, string> exato = v => v == 0 ? "–" : g.Formato != null ? g.Formato(v) : v.ToString("N0", Idioma.Cultura);
                var colunas = (ns > 1 ? g.Series.Select(s => s.Nome) : Enumerable.Empty<string>()).Concat(new[] { "Total".T() });
                numeros.Append(Tabela(colunas, Enumerable.Range(0, n).Select(i => Par(g.Nomes[i],
                    (ns > 1 ? g.Valores[i].Select(exato) : Enumerable.Empty<string>()).Concat(new[] { exato(g.Valores[i].Sum()) })))));
            }

            // Linhas num eixo só de tokens (progressão acumulada, semanas do mês): fio de 2 px, a média mais fina e cinza;
            // o cursor mostra a linha vertical e os valores de todas as linhas naquela posição
            void Linhas(Curvas cv, StringBuilder numeros)
            {
                int n = cv.Rotulos.Length;
                double max = 0;
                foreach (var s in cv.Series) foreach (var v in s.V) if (v.HasValue && v.Value > max) max = v.Value;
                double teto = Curvas.Teto(max);
                string legenda = cv.Resumo;
                if (legenda == null && cv.Series.Count > 0)
                    for (int i = n - 1; i >= 0; i--)
                        if (cv.Series[0].V[i].HasValue)
                        {
                            int k = i;
                            legenda = cv.Nomes[k] + ": " + string.Join(" · ", cv.Series.Where(s => s.V[k].HasValue).Select(s => (s.Curto ?? s.Nome) + " " + Relatorio.Compacto((long)Math.Round(s.V[k].Value))).ToArray());
                            break;
                        }
                Topo(legenda, null, null);

                const float topo = 8, plot = 150, base_ = topo + plot, x1 = W - 14;   // folga para o rótulo do último ponto
                Html.Append("<svg class=\"fig\" viewBox=\"0 0 ").Append(F(W)).Append(' ').Append(F(base_ + 22)).Append("\" role=\"img\">");
                float x0 = Grade(x1, topo, plot, teto, Relatorio.Compacto);
                Func<int, float> px = i => n <= 1 ? (x0 + x1) / 2 : x0 + (x1 - x0) * i / (n - 1);
                Func<double, float> py = v => base_ - (float)(v / teto) * plot;

                // As fracas (médias) embaixo; a primeira linha, o período escolhido, por cima de todas
                foreach (var s in cv.Series.Where(o => o.Fraca).Concat(cv.Series.Where(o => !o.Fraca).Reverse()))
                {
                    string cor = Cor(s.Cor);
                    var pts = new List<string>();
                    for (int i = 0; i <= n; i++)
                    {
                        if (i < n && s.V[i].HasValue) { pts.Add(F(px(i)) + "," + F(py(s.V[i].Value))); continue; }
                        if (pts.Count > 1)
                            Html.Append("<polyline points=\"").Append(string.Join(" ", pts)).Append("\" fill=\"none\" stroke=\"").Append(cor).Append("\" stroke-width=\"").Append(s.Fraca ? "1.5" : "2")
                                .Append("\" stroke-linejoin=\"round\" stroke-linecap=\"round\"/>");
                        else if (pts.Count == 1)
                        {
                            var xy = pts[0].Split(',');
                            Html.Append("<circle cx=\"").Append(xy[0]).Append("\" cy=\"").Append(xy[1]).Append("\" r=\"2.5\" fill=\"").Append(cor).Append("\"/>");
                        }
                        pts.Clear();
                    }
                }
                // O ponto de agora na linha do período escolhido: 8 px com anel de 2 px no branco
                if (cv.Series.Count > 0)
                {
                    var s0 = cv.Series[0];
                    int ult = Array.FindLastIndex(s0.V, v => v.HasValue);
                    if (ult >= 0) Html.Append("<circle cx=\"").Append(F(px(ult))).Append("\" cy=\"").Append(F(py(s0.V[ult].Value))).Append("\" r=\"4\" fill=\"").Append(Cor(s0.Cor)).Append("\" stroke=\"#fff\" stroke-width=\"2\"/>");
                }
                float vaga = n <= 1 ? x1 - x0 : (x1 - x0) / (n - 1);
                for (int i = 0; i < n; i++)
                {
                    int k = i;
                    var dica = cv.Series.Where(s => s.V[k].HasValue).Select(s => s.Nome + ": " + "{0} tokens".T(Relatorio.Compacto((long)Math.Round(s.V[k].Value)))).ToList();
                    if (dica.Count > 0)
                        Html.Append("<g class=\"vaga\"").Append(Dica(new[] { cv.Nomes[i] }.Concat(dica))).Append("><rect class=\"alvo\" x=\"").Append(F(px(i) - vaga / 2)).Append("\" y=\"").Append(F(topo))
                            .Append("\" width=\"").Append(F(vaga)).Append("\" height=\"").Append(F(plot)).Append("\"/><line class=\"cruz\" x1=\"").Append(F(px(i))).Append("\" x2=\"").Append(F(px(i)))
                            .Append("\" y1=\"").Append(F(topo)).Append("\" y2=\"").Append(F(base_)).Append("\"/></g>");
                    Rotulo(cv.Rotulos[i], px(i), base_ + 16, "middle", false);
                }
                Html.Append("</svg>");
                Chaves(cv.Series.Select(s => new KeyValuePair<string, Color>(s.Nome, s.Cor)), true, "solta");

                numeros.Append(Tabela(cv.Series.Select(s => s.Nome), Enumerable.Range(0, n).Where(i => cv.Series.Any(s => s.V[i].HasValue))
                    .Select(i => Par(cv.Nomes[i], cv.Series.Select(s => s.V[i].HasValue ? ((long)Math.Round(s.V[i].Value)).ToString("N0", Idioma.Cultura) : "–")))));
            }

            // Dia da semana × hora em tons do destaque, com a escala no canto de cima
            void MapaDeCalor(Mapa m, StringBuilder numeros)
            {
                long max = 1;
                foreach (var v in m.V) max = Math.Max(max, v);
                int pd = 0, ph = 0;
                for (int d = 0; d < 7; d++) for (int hr = 0; hr < 24; hr++) if (m.V[d, hr] > m.V[pd, ph]) { pd = d; ph = hr; }
                var escala = new StringBuilder("<span class=\"escala\">").Append(E("Menos".T()));
                for (int i = 0; i <= 4; i++) escala.Append("<i style=\"background:").Append(Calor(i * 25 + 1, 101)).Append("\"></i>");
                escala.Append(E("Mais".T())).Append("</span>");
                Topo("Pico: {0}, {1} tokens".T(m.NomesLongos[pd] + ", " + ph.ToString("00") + ":00", Relatorio.Compacto(m.V[pd, ph])), null, escala.ToString());

                const float x0 = 40, topo = 2, cel = 16, passo = 19;
                float wc = (W - x0) / 24f, embaixo = topo + 7 * passo;
                Html.Append("<svg class=\"fig\" viewBox=\"0 0 ").Append(F(W)).Append(' ').Append(F(embaixo + 18)).Append("\" role=\"img\">");
                for (int d = 0; d < 7; d++)
                {
                    float y = topo + d * passo;
                    Rotulo(m.NomesCurtos[d], x0 - 8, y + 12, "end", false);
                    for (int hr = 0; hr < 24; hr++)
                    {
                        long v = m.V[d, hr];
                        string quando = m.NomesLongos[d] + ", " + hr.ToString("00") + ":00–" + ((hr + 1) % 24).ToString("00") + ":00";
                        string quanto = v > 0 ? "{0} tokens".T(Relatorio.Compacto(v)) + (m.Dias[d] > 1 ? " " + "em {0} dias".T(m.Dias[d]) : "") : "sem uso".T();
                        Html.Append("<rect class=\"cel\" x=\"").Append(F(x0 + wc * hr + 1)).Append("\" y=\"").Append(F(y)).Append("\" width=\"").Append(F(wc - 2)).Append("\" height=\"").Append(F(cel))
                            .Append("\" rx=\"3\" fill=\"").Append(v > 0 ? Calor(v, max) : Vazio).Append("\"").Append(Dica(new[] { quando, quanto })).Append("/>");
                    }
                }
                for (int hr = 0; hr < 24; hr += 6) Rotulo(hr.ToString("00") + ":00", x0 + wc * hr + 1, embaixo + 12, "start", false);
                Html.Append("</svg>");

                numeros.Append(Tabela(Enumerable.Range(0, 24).Select(h => h.ToString("00")),
                    Enumerable.Range(0, 7).Select(d => Par(m.NomesLongos[d], Enumerable.Range(0, 24).Select(h => m.V[d, h] > 0 ? Relatorio.Compacto(m.V[d, h]) : "–")))));
            }

            // ---------- tabela dos números ----------
            static KeyValuePair<string, IEnumerable<string>> Par(string nome, IEnumerable<string> valores) { return new KeyValuePair<string, IEnumerable<string>>(nome, valores); }

            static string Tabela(IEnumerable<string> colunas, IEnumerable<KeyValuePair<string, IEnumerable<string>>> linhas)
            {
                var sb = new StringBuilder("<div class=\"tabela\"><table><thead><tr><th></th>");
                foreach (var c in colunas) sb.Append("<th>").Append(E(c)).Append("</th>");
                sb.Append("</tr></thead><tbody>");
                foreach (var l in linhas)
                {
                    sb.Append("<tr><td>").Append(E(l.Key)).Append("</td>");
                    foreach (var v in l.Value) sb.Append("<td>").Append(E(v)).Append("</td>");
                    sb.Append("</tr>");
                }
                return sb.Append("</tbody></table></div>").ToString();
            }
        }
    }
}
