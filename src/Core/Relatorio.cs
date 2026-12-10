using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace Pulso
{
    // Relatórios do livro de consumo: o dia, a semana (segunda a domingo) ou o mês, por provedor, modelo, projeto e
    // dia. Servem a aba Relatórios das Configurações (livro da memória) e a exportação em CSV e HTML. O diagnóstico
    // --relatorio <pasta> [dia|semana|mes] [AAAA-MM-DD] grava os dois arquivos lendo o livro do disco.
    static class Relatorio
    {
        public enum Periodo { Dia, Semana, Mes }

        public class Registro { public string Dia, Provedor, Modelo, Projeto; public Consumo.Linha L; }

        static readonly string[] CodigosPeriodo = { "dia", "semana", "mes" };

        public static int Gerar(string pasta, string periodo, string data)
        {
            int p = Array.IndexOf(CodigosPeriodo, periodo);
            DateTime refe = DateTime.Today, de, ate;
            if (p < 0 || (data != null && !DateTime.TryParseExact(data, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out refe))) return 1;
            Intervalo((Periodo)p, refe, out de, out ate);
            var regs = Registros(de, ate, true);
            Directory.CreateDirectory(pasta);
            string nome = NomeArquivo((Periodo)p, de);
            File.WriteAllText(Path.Combine(pasta, nome + ".csv"), Csv(regs), new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(pasta, nome + ".html"), Html(regs, Titulo((Periodo)p, de, ate, int.MinValue), (Periodo)p != Periodo.Dia), new UTF8Encoding(false));
            Log.Info("relatório de consumo (" + nome + "): " + regs.Count + " linhas em " + pasta);
            return 0;
        }

        // ---------- período ----------
        public static void Intervalo(Periodo p, DateTime refe, out DateTime de, out DateTime ate)
        {
            refe = refe.Date;
            if (p == Periodo.Dia) { de = ate = refe; return; }
            if (p == Periodo.Semana) { de = refe.AddDays(-(((int)refe.DayOfWeek + 6) % 7)); ate = de.AddDays(6); return; }
            de = new DateTime(refe.Year, refe.Month, 1); ate = de.AddMonths(1).AddDays(-1);
        }

        // Uma data dentro do período 'desloc' períodos antes do atual (0 = o atual, -1 = o anterior)
        public static DateTime Referencia(Periodo p, int desloc)
        {
            var hoje = DateTime.Today;
            return p == Periodo.Dia ? hoje.AddDays(desloc) : p == Periodo.Semana ? hoje.AddDays(7 * desloc) : hoje.AddMonths(desloc);
        }

        // "Hoje", "Ontem", "segunda-feira, 6 de outubro de 2026", "6 de outubro a 12 de outubro", "Outubro de 2026"
        public static string Titulo(Periodo p, DateTime de, DateTime ate, int desloc)
        {
            var cult = Idioma.Cultura;
            if (p == Periodo.Dia) return desloc == 0 ? "Hoje".T() : desloc == -1 ? "Ontem".T() : Util.Maiuscula(de.ToString("D", cult));
            if (p == Periodo.Semana)
            {
                string md = cult.DateTimeFormat.MonthDayPattern;
                return "{0} a {1}".T(de.ToString(md, cult), ate.ToString(md, cult) + (ate.Year != DateTime.Today.Year ? " " + ate.Year : ""));
            }
            return Util.Maiuscula(de.ToString("Y", cult));
        }

        public static string NomeArquivo(Periodo p, DateTime de) { return "consumo-" + CodigosPeriodo[(int)p] + "-" + de.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        // ---------- dados ----------
        // Do disco (diagnóstico, com o Pulso fechado) ou da memória (o Pulso aberto grava o disco a cada minuto)
        public static List<Registro> Registros(DateTime de, DateTime ate, bool doDisco)
        {
            var regs = new List<Registro>();
            foreach (var p in Consumo.Provedores)
                foreach (var d in doDisco ? Consumo.Ler(p, de, ate) : Consumo.De(p).Copia(de, ate))
                    foreach (var m in d.Value)
                        foreach (var pr in m.Value)
                            regs.Add(new Registro { Dia = d.Key, Provedor = p, Modelo = m.Key, Projeto = pr.Key, L = pr.Value });
            return regs.OrderBy(r => r.Dia, StringComparer.Ordinal).ThenBy(r => r.Provedor).ThenBy(r => r.Modelo, StringComparer.Ordinal).ThenBy(r => r.Projeto, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Total de tokens de cada provedor em cada hora local do dia (da memória); null se nenhum provedor tem hora
        // nesse dia, como os dias de antes do livro guardar a hora
        public static Dictionary<string, long[]> PorHora(DateTime dia)
        {
            var r = new Dictionary<string, long[]>();
            bool algum = false;
            foreach (var p in Consumo.Provedores)
            {
                var horas = Consumo.De(p).Horas(dia);
                var t = new long[24];
                if (horas != null)
                {
                    algum = true;
                    for (int h = 0; h < 24; h++) if (horas[h] != null) t[h] = horas[h].Total;
                }
                r[p] = t;
            }
            return algum ? r : null;
        }

        // Tokens de cada dia de 'de' a 'ate' (da memória), de todos os provedores ou de um só
        public static Dictionary<DateTime, long> TotaisPorDia(DateTime de, DateTime ate, string provedor)
        {
            var r = new Dictionary<DateTime, long>();
            foreach (var reg in Registros(de, ate, false))
            {
                if (provedor != null && reg.Provedor != provedor) continue;
                var d = Data(reg);
                long v;
                r.TryGetValue(d, out v);
                r[d] = v + reg.L.Total;
            }
            return r;
        }

        // Desde quando algum provedor tem hora: dia sem hora depois disso é dia sem uso, não dia de antes do registro
        public static DateTime? InicioDasHoras
        {
            get
            {
                DateTime? r = null;
                foreach (var p in Consumo.Provedores)
                {
                    var d = Consumo.De(p).InicioDasHoras;
                    if (d.HasValue && (!r.HasValue || d.Value < r.Value)) r = d;
                }
                return r;
            }
        }

        // As 24 horas de um dia somadas entre os provedores (ou de um só); null se o dia não tem hora
        public static long[] HorasDoDia(DateTime dia, string provedor)
        {
            var h = PorHora(dia);
            if (h == null) return null;
            var t = new long[24];
            foreach (var kv in h)
                if (provedor == null || kv.Key == provedor)
                    for (int i = 0; i < 24; i++) t[i] += kv.Value[i];
            return t;
        }

        public static Consumo.Linha Soma(IEnumerable<Registro> rs)
        {
            var t = new Consumo.Linha();
            foreach (var r in rs) t.Somar(r.L);
            return t;
        }

        public static DateTime Data(Registro r) { return DateTime.ParseExact(r.Dia, "yyyy-MM-dd", CultureInfo.InvariantCulture); }

        // ---------- nomes e números ----------
        public static string NomeProvedor(string id) { return id == "claude" ? "Claude Code" : id == "codex" ? "Codex" : id; }
        // O identificador técnico vira o nome que se fala (pedido do dono): "claude-opus-5-5" → "Opus 5.5",
        // "claude-haiku-4-5-20251001" → "Haiku 4.5", "claude-3-5-sonnet-…" → "Sonnet 3.5", "gpt-6.1-sol" → "GPT-6.1 Sol",
        // "codex-auto-review" → "Codex Auto Review". O CSV continua com o identificador, que é o que serve a uma planilha
        public static string NomeModelo(string m)
        {
            if (m == "desconhecido") return "Modelo desconhecido".T();
            if (string.IsNullOrEmpty(m) || System.Text.RegularExpressions.Regex.IsMatch(m, @"^o\d")) return m; // o3, o4-mini: já é o nome
            string s = m.Trim(), extra = "";
            int col = s.IndexOf('[');
            if (col > 0) { extra = " (" + s.Substring(col + 1).TrimEnd(']').ToUpperInvariant() + ")"; s = s.Substring(0, col); }
            s = System.Text.RegularExpressions.Regex.Replace(s, @"-\d{8}$", ""); // data da versão
            Func<string, string> maiuscula = p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p.Substring(1);
            if (s.StartsWith("claude-"))
            {
                var partes = s.Substring(7).Split('-');
                string nome = string.Join(" ", partes.Where(p => !p.All(char.IsDigit)).Select(maiuscula).ToArray());
                string versao = string.Join(".", partes.Where(p => p.Length > 0 && p.All(char.IsDigit)).ToArray());
                return (nome + (versao.Length > 0 ? " " + versao : "")).Trim() + extra;
            }
            if (s.StartsWith("gpt-"))
            {
                var partes = s.Substring(4).Split('-');
                return "GPT-" + partes[0] + (partes.Length > 1 ? " " + string.Join(" ", partes.Skip(1).Select(maiuscula).ToArray()) : "") + extra;
            }
            if (s.Contains("-") && s.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '.'))
                return string.Join(" ", s.Split('-').Select(maiuscula).ToArray()) + extra;
            return m;
        }
        public static string NomeProjeto(string p) { return p.T(); } // "Sem pasta" traduzido; nomes de pasta ficam como estão

        // 950 · 12,3 mil · 4,8 mi · 1,2 bi (no idioma escolhido)
        public static string Compacto(long v)
        {
            var cult = Idioma.Cultura;
            if (v < 1000) return v.ToString("N0", cult);
            if (v < 1000000) return "{0} mil".T((v / 1e3).ToString(v < 10000 ? "0.#" : "0", cult));
            if (v < 1000000000) return "{0} mi".T((v / 1e6).ToString(v < 10000000 ? "0.#" : "0", cult));
            return "{0} bi".T((v / 1e9).ToString("0.#", cult));
        }

        public static string Dolares(double v) { return "US$ " + v.ToString(v < 1 ? "0.00##" : "N2", Idioma.Cultura); }

        // ---------- CSV ----------
        // Ponto e vírgula e vírgula decimal: o Excel em português abre direto, e o BOM preserva os acentos
        public static string Csv(List<Registro> regs)
        {
            var br = new CultureInfo("pt-BR");
            var sb = new StringBuilder("dia;provedor;modelo;projeto;respostas;entrada;cache_lido;cache_gravado;saida;raciocinio;total;peso;custo_usd\r\n");
            foreach (var r in regs)
            {
                var l = r.L;
                sb.Append(string.Join(";", new[]
                {
                    r.Dia, NomeProvedor(r.Provedor), CampoCsv(r.Modelo), CampoCsv(r.Projeto), l.Respostas.ToString(br),
                    l.Tokens[0].ToString(br), l.Tokens[1].ToString(br), l.Tokens[2].ToString(br), l.Tokens[3].ToString(br), l.Tokens[4].ToString(br),
                    l.Total.ToString(br), l.Peso.ToString("0.######", br), l.Custo > 0 ? l.Custo.ToString("0.######", br) : "",
                })).Append("\r\n");
            }
            return sb.ToString();
        }

        static string CampoCsv(string s) { return s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\""; }

        // ---------- página no navegador ----------
        // A folha das três abas dos Relatórios (pedido do dono, 10/12/2026: "sair como se fosse um PDF"): uma A4 clara
        // sobre a mesa cinza, com o logo, o tipo, o período e os filtros no topo. O botão de cima abre a impressão, onde
        // se escolhe "Salvar como PDF"; na impressão só a folha sai. Os gráficos chegam prontos em SVG no 'corpo'
        // (Configuracoes.Pagina.cs), e o que tem data-dica mostra a dica sob o cursor
        public static string Pagina(string tipo, string titulo, string filtros, string corpo, IEnumerable<string> notas, string acento)
        {
            var cult = Idioma.Cultura;
            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"").Append(cult.Name).Append("\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            sb.Append("<title>").Append(E(tipo)).Append(" · ").Append(E(titulo)).Append("</title><style>:root{--acento:").Append(acento ?? "#0a7aff").Append("}").Append(Estilo).Append("</style></head><body>");
            sb.Append("<div class=\"acoes\"><div><span>").Append(E("Na janela de impressão, escolha “Salvar como PDF”.".T())).Append("</span><button type=\"button\" onclick=\"window.print()\">")
              .Append(E("Imprimir ou salvar em PDF".T())).Append("</button></div></div>");
            sb.Append("<main class=\"folha\"><header class=\"topo\"><span class=\"marca\">").Append(Logo).Append("Pulso</span><span>")
              .Append(E("Gerado em {0}".T(DateTime.Now.ToString("g", cult)))).Append("</span></header>");
            sb.Append("<div class=\"capa\"><p class=\"tipo\">").Append(E(tipo)).Append("</p><h1>").Append(E(titulo)).Append("</h1>");
            if (filtros != null) sb.Append("<p class=\"filtros\">").Append(E(filtros)).Append("</p>");
            sb.Append("</div>").Append(corpo).Append("<footer>");
            foreach (var n in notas) if (n != null) sb.Append("<p>").Append(E(n)).Append("</p>");
            sb.Append("</footer></main><div id=\"dica\" hidden></div><script>").Append(Script).Append("</script></body></html>");
            return sb.ToString();
        }

        public static string NotaDosTokens
        {
            get { return "Total = entrada + cache lido + cache gravado + saída (o raciocínio já está na saída). A porcentagem é a fatia dos tokens; US$ é o preço de API equivalente, não uma cobrança.".T(); }
        }

        // A página do diagnóstico --relatorio (sem a janela, então sem os gráficos): o resumo e as tabelas
        public static string Html(List<Registro> regs, string titulo, bool porDia)
        {
            var corpo = new StringBuilder();
            if (regs.Count == 0) corpo.Append("<p class=\"legenda\">").Append(E("Nada registrado neste período.".T())).Append("</p>");
            else
            {
                var t = Soma(regs);
                corpo.Append("<div class=\"cifras\">");
                Cifra(corpo, "Tokens".T(), Compacto(t.Total));
                Cifra(corpo, "Respostas".T(), t.Respostas.ToString("N0", Idioma.Cultura));
                if (t.Custo > 0) Cifra(corpo, "Custo equivalente".T(), Dolares(t.Custo));
                corpo.Append("</div><section class=\"tabelas\">").Append(Tabelas(regs, porDia)).Append("</section>");
            }
            return Pagina("Consumo".T(), titulo, null, corpo.ToString(), new[] { NotaDosTokens }, null);
        }

        public static void Cifra(StringBuilder sb, string rotulo, string valor)
        {
            sb.Append("<div class=\"cifra\"><span class=\"rot\">").Append(E(rotulo)).Append("</span><span class=\"val\">").Append(E(valor)).Append("</span></div>");
        }

        // Cada tipo de token por provedor, modelo e projeto (e por dia, no diagnóstico): o apêndice da Visão geral
        public static string Tabelas(List<Registro> regs, bool porDia)
        {
            var cult = Idioma.Cultura;
            var sb = new StringBuilder();
            var provedores = regs.Select(r => r.Provedor).Distinct().ToList();
            if (provedores.Count > 1)
            {
                sb.Append("<h3>").Append(E("Por provedor".T())).Append("</h3>");
                Tabela(sb, "Provedor".T(), Agrupar(regs, r => NomeProvedor(r.Provedor)));
            }
            sb.Append("<h3>").Append(E("Por modelo".T())).Append("</h3>");
            Tabela(sb, "Modelo".T(), Agrupar(regs, r => NomeModelo(r.Modelo)));
            sb.Append("<h3>").Append(E("Por projeto".T())).Append("</h3>");
            Tabela(sb, "Projeto".T(), Agrupar(regs, r => NomeProjeto(r.Projeto)));
            if (porDia)
            {
                sb.Append("<h3>").Append(E("Por dia".T())).Append("</h3>");
                Cruzada(sb, "Dia".T(), regs, r => Data(r).ToString("ddd " + cult.DateTimeFormat.ShortDatePattern, cult), provedores, false);
            }
            return sb.ToString();
        }

        static List<KeyValuePair<string, Consumo.Linha>> Agrupar(List<Registro> rs, Func<Registro, string> chave)
        {
            return rs.GroupBy(chave, StringComparer.OrdinalIgnoreCase).Select(g => new KeyValuePair<string, Consumo.Linha>(g.Key, Soma(g))).ToList();
        }

        static void Tabela(StringBuilder sb, string rotulo, List<KeyValuePair<string, Consumo.Linha>> linhas)
        {
            long total = linhas.Sum(l => l.Value.Total);
            bool custo = linhas.Any(l => l.Value.Custo > 0);
            sb.Append("<div class=\"tabela\"><table><thead><tr><th>").Append(E(rotulo)).Append("</th>");
            foreach (var t in new[] { "Respostas", "Entrada", "Cache lido", "Cache gravado", "Saída", "Raciocínio", "Total", "% dos tokens" }) sb.Append("<th>").Append(E(t.T())).Append("</th>");
            sb.Append(custo ? "<th>US$</th>" : "").Append("</tr></thead><tbody>");
            foreach (var kv in linhas.OrderByDescending(l => l.Value.Total))
            {
                var l = kv.Value;
                sb.Append("<tr><td>").Append(E(kv.Key)).Append("</td>").Append(N(l.Respostas)).Append(N(l.Tokens[0])).Append(N(l.Tokens[1])).Append(N(l.Tokens[2]))
                  .Append(N(l.Tokens[3])).Append(N(l.Tokens[4])).Append(N(l.Total)).Append(Pct(total > 0 ? (double)l.Total / total : 0));
                if (custo) sb.Append("<td>").Append(l.Custo > 0 ? l.Custo.ToString("N2", Idioma.Cultura) : "–").Append("</td>");
                sb.Append("</tr>");
            }
            sb.Append("</tbody></table></div>");
        }

        // Total de tokens de cada provedor por linha (projeto ou dia), com a fatia no total
        static void Cruzada(StringBuilder sb, string rotulo, List<Registro> regs, Func<Registro, string> chave, List<string> provedores, bool ordenarPorTotal)
        {
            long totalGeral = Soma(regs).Total;
            sb.Append("<div class=\"tabela\"><table><thead><tr><th>").Append(E(rotulo)).Append("</th>");
            foreach (var p in provedores) sb.Append("<th>").Append(NomeProvedor(p)).Append("</th>");
            sb.Append("<th>").Append(E("Total".T())).Append("</th><th>").Append(E("% dos tokens".T())).Append("</th></tr></thead><tbody>");
            var grupos = regs.GroupBy(chave, StringComparer.OrdinalIgnoreCase).Select(g => new { Nome = g.Key, Itens = g.ToList(), Total = g.Sum(r => r.L.Total) });
            foreach (var g in ordenarPorTotal ? grupos.OrderByDescending(g => g.Total) : grupos)
            {
                sb.Append("<tr><td>").Append(E(g.Nome)).Append("</td>");
                foreach (var p in provedores) sb.Append(N(g.Itens.Where(r => r.Provedor == p).Sum(r => r.L.Total)));
                sb.Append(N(g.Total)).Append(Pct(totalGeral > 0 ? (double)g.Total / totalGeral : 0)).Append("</tr>");
            }
            sb.Append("</tbody></table></div>");
        }

        static string N(long v) { return "<td>" + (v == 0 ? "–" : v.ToString("N0", Idioma.Cultura)) + "</td>"; }

        static string Pct(double f)
        {
            return "<td class=\"pct\"><span class=\"barra\" style=\"width:" + Math.Round(Math.Min(1, f) * 100, 1).ToString(CultureInfo.InvariantCulture) +
                   "%\"></span><span>" + (f * 100).ToString("0.0", Idioma.Cultura) + "%</span></td>";
        }

        public static string E(string s) { return WebUtility.HtmlEncode(s); }

        // ---------- aba Gráficos ----------
        // Os números de cada gráfico em formato longo (gráfico; item; série; valor), que a planilha vira tabela dinâmica.
        // Cada linha: { gráfico, item, série, valor } — valor long (tokens), double (US$) ou texto ("+14%", "Qua 21")
        public static string CsvGraficos(List<object[]> linhas)
        {
            var br = new CultureInfo("pt-BR");
            var sb = new StringBuilder("grafico;item;serie;valor\r\n");
            foreach (var l in linhas)
            {
                object v = l[3];
                string valor = v is long ? ((long)v).ToString(br) : v is double ? ((double)v).ToString("0.######", br) : CampoCsv(Convert.ToString(v, br));
                sb.Append(CampoCsv((string)l[0])).Append(';').Append(CampoCsv((string)l[1])).Append(';').Append(CampoCsv((string)l[2])).Append(';').Append(valor).Append("\r\n");
            }
            return sb.ToString();
        }

        // ---------- aba API ----------
        // O esforço como o atalho o anota (low…max) virando o nome que se fala; vazio = o padrão do modelo
        public static string NomeEsforco(string e)
        {
            switch ((e ?? "").ToLowerInvariant())
            {
                case "low": return "baixo".T();
                case "medium": return "médio".T();
                case "high": return "alto".T();
                case "xhigh": return "extra alto".T();
                case "max": return "máximo".T();
                default: return "padrão do modelo".T();
            }
        }

        public static string NomeModeloDaApi(string m) { return NomeModelo(string.IsNullOrEmpty(m) ? "desconhecido" : m); }

        static string Valor(double usd) { return usd.ToString(usd < 1 ? "0.00##" : "N2", Idioma.Cultura); }

        // Uma linha por tarefa do período, na ordem em que foram feitas; o modelo fica com o identificador, como nas outras
        // planilhas (é o que serve a uma tabela dinâmica)
        public static string CsvApi(List<TarefaDaApi> tarefas)
        {
            var br = new CultureInfo("pt-BR");
            var sb = new StringBuilder("quando;modelo;esforco;custo_usd;tokens_entrada;tokens_saida;erro\r\n");
            foreach (var t in tarefas.OrderBy(t => t.Quando))
                sb.Append(string.Join(";", new[]
                {
                    t.Quando.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), CampoCsv(t.Modelo ?? ""), CampoCsv(t.Esforco ?? ""),
                    t.Custo.ToString("0.######", br), t.Entrada.ToString(br), t.Saida.ToString(br), t.Erro ? "sim".T() : "não".T(),
                })).Append("\r\n");
            return sb.ToString();
        }
        // Todas as tarefas do período, das mais recentes para as mais antigas: o apêndice da página da aba API
        public static string TabelaDeTarefas(List<TarefaDaApi> tarefas)
        {
            var cult = Idioma.Cultura;
            var sb = new StringBuilder("<div class=\"tabela\"><table><thead><tr><th>");
            sb.Append(E("Quando".T())).Append("</th>");
            foreach (var t in new[] { "Modelo", "Esforço" }) sb.Append("<th class=\"txt\">").Append(E(t.T())).Append("</th>");
            foreach (var t in new[] { "Entrada", "Saída" }) sb.Append("<th>").Append(E(t.T())).Append("</th>");
            sb.Append("<th>US$</th><th>").Append(E("Erro".T())).Append("</th></tr></thead><tbody>");
            foreach (var t in tarefas.OrderByDescending(t => t.Quando))
                sb.Append("<tr><td>").Append(E(t.Quando.ToString("g", cult))).Append("</td><td class=\"txt\">").Append(E(NomeModeloDaApi(t.Modelo))).Append("</td><td class=\"txt\">")
                  .Append(E(NomeEsforco(t.Esforco))).Append("</td>").Append(N(t.Entrada)).Append(N(t.Saida)).Append("<td>").Append(Valor(t.Custo))
                  .Append("</td><td>").Append(t.Erro ? E("sim".T()) : "–").Append("</td></tr>");
            sb.Append("</tbody></table></div>");
            return sb.ToString();
        }

        // O logo do Pulso (Glifos.Logo) em SVG: disco, trilho, arco de 250° e miolo
        const string Logo = "<svg width=\"22\" height=\"22\" viewBox=\"0 0 100 100\" aria-hidden=\"true\"><circle cx=\"50\" cy=\"50\" r=\"46\"/>" +
            "<circle cx=\"50\" cy=\"50\" r=\"33.5\" fill=\"none\" stroke=\"#303030\" stroke-width=\"15\"/>" +
            "<path d=\"M50 16.5A33.5 33.5 0 1 1 18.52 61.46\" fill=\"none\" stroke=\"#00ff88\" stroke-width=\"15\" stroke-linecap=\"round\"/>" +
            "<circle cx=\"50\" cy=\"50\" r=\"13\" fill=\"#e8e8ea\"/></svg>";

        // A dica sob o cursor: a primeira linha do data-dica em destaque e o resto embaixo (textContent: o nome de um
        // projeto ou modelo nunca vira HTML)
        const string Script =
            "(function(){var d=document.getElementById('dica');function some(){d.hidden=true}" +
            "document.addEventListener('pointermove',function(e){var t=e.target.closest?e.target.closest('[data-dica]'):null;if(!t){some();return}" +
            "var l=t.getAttribute('data-dica').split('\\n');d.textContent='';for(var i=0;i<l.length;i++){var s=document.createElement(i?'span':'strong');s.textContent=l[i];d.appendChild(s)}" +
            "d.hidden=false;var r=d.getBoundingClientRect(),x=e.clientX+14,y=e.clientY+16;if(x+r.width>innerWidth-8)x=e.clientX-r.width-14;if(y+r.height>innerHeight-8)y=e.clientY-r.height-16;" +
            "d.style.left=Math.max(8,x)+'px';d.style.top=Math.max(8,y)+'px'});document.addEventListener('pointerleave',some);addEventListener('scroll',some,true)})();";

        // Folha clara de propósito, também com o Windows escuro: é um documento, para ler, imprimir e enviar. Na impressão
        // saem só a folha e os números abertos; as cores dos gráficos saem como na tela
        const string Fonte = "'Segoe UI Variable Text','Segoe UI',system-ui,sans-serif";
        const string Titulos = "'Segoe UI Variable Display','Segoe UI',system-ui,sans-serif";
        const string Estilo =
            ":root{--mesa:#e9eaee;--papel:#fff;--tinta:#1d1d1f;--fraca:#6b6b72;--fio:#e4e4e9;--grade:#eeeef2;--trilho:#efeff2;color-scheme:light}" +
            "*{box-sizing:border-box}html{-webkit-print-color-adjust:exact;print-color-adjust:exact}" +
            "body{margin:0;background:var(--mesa);color:var(--tinta);font:13.5px/1.5 " + Fonte + "}" +
            ".acoes{position:sticky;top:0;z-index:3;background:rgba(233,234,238,.92);backdrop-filter:blur(8px)}" +
            ".acoes>div{width:210mm;max-width:calc(100% - 24px);margin:0 auto;padding:10px 0;display:flex;align-items:center;justify-content:space-between;gap:16px;color:var(--fraca);font-size:12.5px}" +
            "button{font:600 13px/1 " + Fonte + ";color:#fff;background:var(--acento);border:0;border-radius:6px;padding:9px 14px;cursor:pointer;white-space:nowrap}" +
            "button:hover{filter:brightness(1.1)}button:focus-visible,summary:focus-visible{outline:2px solid var(--tinta);outline-offset:2px}" +
            ".folha{display:block;width:210mm;max-width:calc(100% - 24px);margin:2px auto 40px;background:var(--papel);border-radius:6px;" +
            "box-shadow:0 1px 2px rgba(0,0,0,.06),0 12px 32px rgba(0,0,0,.08);padding:14mm 16mm 12mm}" +
            ".topo{display:flex;align-items:center;justify-content:space-between;gap:16px;font-size:12px;color:var(--fraca)}" +
            ".marca{display:flex;align-items:center;gap:8px;font:600 14px/1 " + Titulos + ";color:var(--tinta)}" +
            ".capa{margin:30px 0 4px;padding-bottom:18px;border-bottom:2px solid var(--tinta)}" +
            ".tipo{margin:0 0 6px;font-size:13px;font-weight:600;color:var(--fraca)}" +
            "h1{margin:0;font:600 30px/1.15 " + Titulos + ";letter-spacing:-.01em}.filtros{margin:8px 0 0;color:var(--fraca)}" +
            ".bloco{padding:22px 0 20px;border-bottom:1px solid var(--fio);break-inside:avoid}.bloco.longo{break-inside:auto}" +
            "h2{margin:0;font:600 16px/1.3 " + Titulos + ";break-after:avoid}h3{margin:20px 0 8px;font:600 13.5px/1.3 " + Titulos + "}" +
            ".ajuda{margin:3px 0 0;color:var(--fraca);font-size:12.5px;max-width:78ch}.legenda{margin:10px 0 0;color:var(--fraca);font-size:12.5px;max-width:80ch}" +
            ".cifras{display:grid;grid-template-columns:repeat(auto-fit,minmax(130px,1fr));gap:12px 24px;margin:16px 0 2px}" +
            ".cifras+.cifras{margin-top:14px;padding-top:14px;border-top:1px solid var(--grade)}" +
            ".cifra .rot{display:block;font-size:12px;color:var(--fraca)}.cifra .val{display:block;margin-top:2px;font:600 22px/1.25 " + Titulos + "}" +
            ".fig-topo{display:flex;justify-content:space-between;align-items:baseline;flex-wrap:wrap;gap:6px 20px;margin:14px 0 8px;font-size:12.5px;color:var(--fraca)}" +
            ".chaves{display:flex;flex-wrap:wrap;gap:4px 16px}.chaves.solta{margin-top:12px}" +
            ".chave{display:inline-flex;align-items:center;gap:6px;color:var(--fraca);font-size:12.5px}.chave b{font-weight:400;color:var(--tinta)}" +
            ".sw{display:inline-block;width:10px;height:10px;border-radius:2.5px;flex:none}.tr{display:inline-block;width:16px;height:2px;border-radius:1px;flex:none}" +
            ".amostra{display:inline-block;width:22px;flex:none}.amostra.grossa{height:6px;border-radius:3px}.amostra.fina{height:3px;border-radius:1.5px;background:#a1a1a6}" +
            ".escala{display:inline-flex;align-items:center;gap:3px}.escala i{width:11px;height:11px;border-radius:3px}.escala i:first-of-type{margin-left:4px}.escala i:last-of-type{margin-right:4px}" +
            "svg.fig{display:block;width:100%;height:auto;overflow:visible}" +
            ".fig text{font:11px " + Fonte + ";fill:var(--fraca)}.fig .hoje{fill:var(--tinta);font-weight:600}" +
            ".fig .grade{stroke:var(--grade);stroke-width:1}.fig .base{stroke:#d2d2d8;stroke-width:1}" +
            ".fig .alvo{fill:transparent}.fig .col:hover .alvo,.fig .vaga:hover .alvo{fill:rgba(0,0,0,.035)}" +
            ".fig .cruz{stroke:#8e8e93;stroke-width:1;opacity:0}.fig .vaga:hover .cruz{opacity:1}.fig .cel:hover{stroke:var(--tinta);stroke-width:1.5}" +
            ".fig .total{font:600 20px " + Titulos + ";fill:var(--tinta)}" +
            ".rosca{display:flex;align-items:center;gap:32px;margin-top:16px}.rosca svg{width:150px;flex:none}" +
            ".rosca ul{list-style:none;margin:0;padding:0;flex:1;min-width:0}" +
            ".rosca li{display:flex;align-items:center;gap:8px;padding:6px 0;border-bottom:1px solid var(--grade)}.rosca li:last-child{border-bottom:0}" +
            ".rosca li .nome{flex:1;min-width:0}.rosca li .valor{color:var(--fraca)}" +
            ".lado{display:flex;justify-content:space-between;align-items:baseline;gap:12px}.lado .nome{display:flex;align-items:center;gap:8px;min-width:0}" +
            ".valor{font-variant-numeric:tabular-nums;white-space:nowrap}" +
            ".fatia,.cmp-linha{padding:10px 0;break-inside:avoid}.fatia+.fatia,.cmp-linha+.cmp-linha{border-top:1px solid var(--grade)}.fatia:first-of-type,.cmp-linha:first-child{padding-top:12px}" +
            ".glifo{width:15px;height:15px;fill:var(--tinta);flex:none}" +
            ".trilho{height:6px;margin:7px 0 5px;background:var(--trilho);border-radius:3px}" +
            ".cheio{display:flex;gap:2px;height:100%;min-width:4px;border-radius:3px;overflow:hidden}.cheio i{flex-basis:0;min-width:1px}" +
            ".detalhe{font-size:12px;color:var(--fraca)}" +
            ".cmp-linha .valor{color:var(--fraca)}.duas i{display:block}.duas .agora{height:8px;margin-top:8px;border-radius:4px;min-width:4px}" +
            ".duas .agora.vazia{min-width:0}.duas .antes{height:3px;margin-top:3px;border-radius:1.5px;background:#a1a1a6;min-width:3px}" +
            "details.dados{margin-top:14px}details summary{cursor:pointer;width:max-content;font-size:12.5px;font-weight:600;color:var(--tinta)}" +
            "details.apendice{padding:20px 0 4px;border-bottom:1px solid var(--fio)}details.apendice>summary{font:600 16px/1.3 " + Titulos + "}" +
            ".tabela{overflow-x:auto;margin-top:8px;border:1px solid var(--fio);border-radius:8px}" +
            "table{border-collapse:collapse;width:100%;font-size:12.5px;font-variant-numeric:tabular-nums}" +
            "th,td{padding:6px 10px;text-align:right;white-space:nowrap;border-bottom:1px solid var(--grade)}" +
            "th{font-size:11.5px;font-weight:600;color:var(--fraca);background:#fafafb}th:first-child,td:first-child,.txt{text-align:left}" +
            "td:first-child{white-space:normal}tbody tr:last-child td{border-bottom:0}" +
            ".pct{position:relative;min-width:84px}.pct .barra{position:absolute;right:0;top:7px;bottom:7px;background:#e6eefb;border-radius:3px}.pct>span:last-child{position:relative}" +
            "footer{margin-top:18px;color:var(--fraca);font-size:11.5px}footer p{margin:4px 0;max-width:92ch}" +
            "#dica{position:fixed;z-index:9;pointer-events:none;background:#fff;color:var(--tinta);border:1px solid var(--fio);border-radius:8px;" +
            "box-shadow:0 6px 20px rgba(0,0,0,.12);padding:7px 10px;font-size:12px;line-height:1.45;max-width:300px}" +
            "#dica strong{display:block;font-weight:600}#dica span{display:block;color:var(--fraca)}" +
            "@page{size:A4;margin:12mm 12mm 14mm}" +
            "@media print{body{background:#fff}.acoes,#dica{display:none}.folha{width:auto;max-width:none;margin:0;padding:0;border-radius:0;box-shadow:none}" +
            "details:not([open]){display:none}details.dados>summary{display:none}.tabela{overflow:visible}tr{break-inside:avoid}}" +
            "@media (max-width:640px){.folha{padding:24px 18px}h1{font-size:24px}.acoes>div>span{display:none}.rosca{flex-direction:column;align-items:stretch}.rosca svg{align-self:center}}";
    }
}
