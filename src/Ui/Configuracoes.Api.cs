using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Pulso
{
    // Aba Relatórios › API (pedido do dono, 10/12/2026): as tarefas pagas pelos créditos de API, lidas do registro do
    // atalho claude-credito deste computador (~/.claude-credito/uso.csv). Usa o mesmo período das outras abas; o primeiro
    // bloco é sempre o ciclo atual do crédito, o mesmo número do anel da API na cápsula. Sem chave ou sem tarefas, os
    // blocos aparecem vazios e dizem o que falta
    partial class Configuracoes
    {
        List<Bloco> RelatorioDaApi(DateTime de, DateTime ate)
        {
            var cult = Idioma.Cultura;
            bool escuro = Escuro;
            List<TarefaDaApi> todas;
            try { todas = ApiAnthropic.Tarefas(); }
            catch (Exception e) { Log.Erro("ler o registro do claude-credito", e); todas = new List<TarefaDaApi>(); }
            bool comChave = CofreDaApi.Tem || CofreDaApi.TemAntiga;
            var tarefas = todas.Where(t => t.Quando.Date >= de && t.Quando.Date <= ate).ToList();

            // Cada modelo com a mesma cor em qualquer período: a ordem das cores é a do gasto em todo o registro
            var cores = todas.GroupBy(t => t.Modelo ?? "", StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(t => t.Custo))
                .Select((g, i) => new { g.Key, i }).ToDictionary(x => x.Key, x => x.i, StringComparer.OrdinalIgnoreCase);
            Func<string, int> ordem = m => { int i; return cores.TryGetValue(m ?? "", out i) ? i : int.MaxValue; };
            Func<string, Color> corDo = m => ordem(m) < 6 ? Categoria(ordem(m), escuro) : CorOutros(escuro);
            Func<Color, double, List<KeyValuePair<Color, double>>> pedaco = (cor, parte) => new List<KeyValuePair<Color, double>> { new KeyValuePair<Color, double>(cor, parte) };

            var blocos = new List<Bloco> { BlocoDoCiclo(todas, comChave) };

            // Resumo do período escolhido
            double soma = tarefas.Sum(t => t.Custo);
            long entrada = tarefas.Sum(t => t.Entrada), saida = tarefas.Sum(t => t.Saida);
            int comErro = tarefas.Count(t => t.Erro);
            var resumo = new Numeros();
            resumo.Itens.Add(new KeyValuePair<string, string>("Gasto".T(), Relatorio.Dolares(soma)));
            resumo.Itens.Add(new KeyValuePair<string, string>("Tarefas".T(), tarefas.Count.ToString("N0", cult)));
            resumo.Itens.Add(new KeyValuePair<string, string>("Tokens".T(), Relatorio.Compacto(entrada + saida)));
            resumo.Itens.Add(new KeyValuePair<string, string>("Média por tarefa".T(), tarefas.Count > 0 ? Relatorio.Dolares(soma / tarefas.Count) : "—"));
            string detalhe = "Entrada {0} · saída {1}".T(Relatorio.Compacto(entrada), Relatorio.Compacto(saida));
            if (comErro > 0) detalhe += " · " + (comErro == 1 ? "1 tarefa terminou com erro".T() : "{0} tarefas terminaram com erro".T(comErro));
            blocos.Add(B("Resumo".T(), resumo, L(detalhe)));

            // Gasto por dia (semana e mês) ou por hora (dia), empilhado por modelo; o valor vai em milionésimos de dólar
            // (o gráfico soma inteiros) e volta a dólar na legenda
            var modelos = tarefas.Select(t => t.Modelo ?? "").Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(ordem).ToList();
            var grafico = new Grafico
            {
                Id = "api-col",
                Series = modelos.Select(m => new Serie { Chave = m, Nome = Relatorio.NomeModeloDaApi(m), Cor = corDo(m) }).ToList(),
                Formato = v => Relatorio.Dolares(v / 1e6),
            };
            Func<IEnumerable<TarefaDaApi>, long[]> porModelo = ts => modelos
                .Select(m => (long)Math.Round(ts.Where(t => string.Equals(t.Modelo ?? "", m, StringComparison.OrdinalIgnoreCase)).Sum(t => t.Custo) * 1e6)).ToArray();
            if (relPeriodo != Relatorio.Periodo.Dia)
            {
                bool mes = relPeriodo == Relatorio.Periodo.Mes;
                grafico.Ocupacao = mes ? 0.66f : 0.5f;
                var dias = new List<DateTime>();
                for (var d = de; d <= ate; d = d.AddDays(1))
                {
                    var dia = d;
                    if (dia == DateTime.Today) grafico.Destaque = dias.Count;
                    dias.Add(dia);
                    grafico.Valores.Add(porModelo(tarefas.Where(t => t.Quando.Date == dia)));
                    bool rotular = !mes || dia.Day == 1 || dia.Day % 5 == 0 || dia == ate && dia.Day % 5 > 1;
                    grafico.Rotulos.Add(rotular ? (mes ? dia.Day.ToString(cult) : dia.ToString("ddd", cult)) : null);
                    grafico.Nomes.Add(Util.Maiuscula(dia.ToString("ddd " + cult.DateTimeFormat.MonthDayPattern, cult)));
                }
                grafico.Clicavel = i => dias[i] <= DateTime.Today;
                grafico.Abrir = i => Abrir(Relatorio.Periodo.Dia, dias[i]);
                blocos.Add(BA("Gasto por dia".T(), "Clique num dia para ver as horas dele.".T(), grafico));
            }
            else
            {
                grafico.Ocupacao = 0.62f;
                for (int hr = 0; hr < 24; hr++)
                {
                    int hora = hr;
                    grafico.Valores.Add(porModelo(tarefas.Where(t => t.Quando.Hour == hora)));
                    grafico.Rotulos.Add(hr % 6 == 0 ? hr.ToString("00") + ":00" : null);
                    grafico.Nomes.Add(hr.ToString("00") + ":00–" + ((hr + 1) % 24).ToString("00") + ":00");
                }
                if (de == DateTime.Today) grafico.Destaque = DateTime.Now.Hour;
                blocos.Add(BA("Gasto por hora".T(), "Gasto de cada hora do dia, no horário deste computador.".T(), grafico));
            }

            // Por modelo: a fatia do gasto de cada um
            if (tarefas.Count == 0) blocos.Add(B("Por modelo".T(), L("Sem tarefas neste período.".T())));
            else
                blocos.Add(B("Por modelo".T(), tarefas.GroupBy(t => t.Modelo ?? "", StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(t => t.Custo)).Select(g =>
                {
                    double custo = g.Sum(t => t.Custo), parte = soma > 0 ? custo / soma : 0;
                    int n = g.Count();
                    return (Linha)new Fatia
                    {
                        Nome = Relatorio.NomeModeloDaApi(g.Key), Parte = parte, Segmentos = pedaco(corDo(g.Key), parte),
                        Detalhe = (n == 1 ? "1 tarefa · {0}".T(Relatorio.Dolares(custo)) : "{0} tarefas · {1}".T(n.ToString("N0", cult), Relatorio.Dolares(custo)))
                            + " · " + "{0} tokens".T(Relatorio.Compacto(g.Sum(t => t.Entrada + t.Saida))),
                    };
                }).ToArray()));

            // As tarefas do período, das mais recentes para as mais antigas
            if (tarefas.Count > 0)
            {
                var recentes = tarefas.OrderByDescending(t => t.Quando).Take(12).ToList();
                double maior = Math.Max(1e-9, recentes.Max(t => t.Custo));
                var linhas = recentes.Select(t => (Linha)new Fatia
                {
                    Nome = t.Quando.ToString("d MMM, HH:mm", cult) + " · " + Relatorio.NomeModeloDaApi(t.Modelo),
                    Valor = Relatorio.Dolares(t.Custo),
                    Parte = t.Custo / maior, Segmentos = pedaco(corDo(t.Modelo), t.Custo / maior),
                    Detalhe = "Esforço {0}".T(Relatorio.NomeEsforco(t.Esforco)) + " · " + "{0} tokens de entrada, {1} de saída".T(Relatorio.Compacto(t.Entrada), Relatorio.Compacto(t.Saida))
                        + (t.Erro ? " · " + "terminou com erro".T() : ""),
                }).ToList();
                if (tarefas.Count > recentes.Count) linhas.Add(L("E mais {0} tarefas neste período.".T((tarefas.Count - recentes.Count).ToString("N0", cult))));
                blocos.Add(BA("Tarefas".T(), "As mais recentes primeiro. A barra compara o custo de cada uma com a mais cara da lista.".T(), linhas.ToArray()));
            }

            string legenda = "Tarefas feitas pelo atalho claude-credito neste computador; o que foi feito em outro computador não entra. O saldo de verdade fica no Console da Anthropic.".T();
            if (tarefas.Count == 0)
            {
                blocos.Add(B(null, L(legenda)));
                return blocos;
            }
            // Exportar como nas outras abas: a planilha com uma linha por tarefa; no navegador, os mesmos blocos e, se a
            // lista daqui parou nas 12 mais recentes, todas as tarefas recolhidas no fim (pedido do dono, 10/12/2026: "os
            // três relatórios com as mesmas funções de exportar")
            var desenhados = blocos.ToList();
            string titulo = Relatorio.Titulo(relPeriodo, de, ate, int.MinValue);
            string arquivo = "api" + Relatorio.NomeArquivo(relPeriodo, de).Substring("consumo".Length);
            string todasAsTarefas = tarefas.Count > 12 ? Apendice("Todas as tarefas ({0})".T(tarefas.Count.ToString("N0", cult)), Relatorio.TabelaDeTarefas(tarefas)) : null;
            blocos.Add(BA("Exportar".T(), legenda, new Exportacao
            {
                Id = "rel-api-exp",
                Csv = delegate { SalvarCsv(arquivo, () => Relatorio.CsvApi(tarefas)); },
                Html = delegate { AbrirHtml(arquivo, () => PaginaDosBlocos("Créditos de API".T(), titulo, null, desenhados, todasAsTarefas, legenda)); },
            }));
            return blocos;
        }

        // O ciclo atual do crédito: gasto, crédito e sobra, como o anel da API e o -Total do atalho contam
        Bloco BlocoDoCiclo(List<TarefaDaApi> todas, bool comChave)
        {
            string titulo = "Crédito deste ciclo".T();
            string ajuda = "Do dia em que o crédito renova até o mesmo dia do mês seguinte: é o número do anel da API na cápsula.".T();
            if (!comChave && todas.Count == 0)
                return BA(titulo, ajuda, L("Nenhuma chave da API neste computador. Ponha a chave em Contas › API Anthropic para o Pulso registrar as tarefas pagas pelos créditos.".T()));
            var cult = Idioma.Cultura;
            double? informado;
            int dia;
            CicloDaApi.Ler(out informado, out dia);
            string plano;
            double? doPlano = ApiAnthropic.CreditoDoPlano(out plano);
            double? credito = informado ?? doPlano;
            DateTime inicio, fim;
            CicloDaApi.Periodo(dia, DateTime.Now, out inicio, out fim);
            var doCiclo = todas.Where(t => t.Quando >= inicio && t.Quando < fim).ToList();
            double gasto = doCiclo.Sum(t => t.Custo);

            var numeros = new Numeros();
            numeros.Itens.Add(new KeyValuePair<string, string>("Gasto".T(), Relatorio.Dolares(gasto)));
            if (credito.HasValue)
            {
                numeros.Itens.Add(new KeyValuePair<string, string>("Crédito".T(), Relatorio.Dolares(credito.Value)));
                numeros.Itens.Add(new KeyValuePair<string, string>("Sobra".T(), Relatorio.Dolares(Math.Max(0, credito.Value - gasto))));
            }
            numeros.Itens.Add(new KeyValuePair<string, string>("Tarefas".T(), doCiclo.Count.ToString("N0", cult)));
            string periodo = "De {0} a {1}, renova todo dia {2}".T(inicio.ToString("d MMM", cult), fim.ToString("d MMM", cult), dia);
            if (!credito.HasValue) return BA(titulo, ajuda, numeros, L(periodo + ". " + "O plano {0} não tem crédito de API: informe o crédito na janela da chave".T(plano) + "."));
            string origem = informado.HasValue ? "valor informado por você".T() : plano != null ? "crédito do plano {0}".T(plano) : "crédito padrão".T();
            double parte = credito.Value > 0 ? gasto / credito.Value : 0;
            return BA(titulo, ajuda, numeros, new Fatia
            {
                Nome = "Usado do crédito".T(), Parte = parte,
                Segmentos = new List<KeyValuePair<Color, double>> { new KeyValuePair<Color, double>(c.Accent, parte) },
                Detalhe = periodo + " · " + origem,
            });
        }

    }
}
