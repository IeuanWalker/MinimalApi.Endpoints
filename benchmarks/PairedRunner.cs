using System.Diagnostics;
using System.Text.Json;

namespace MinimalApi.Endpoints.Benchmarks;

static class PairedRunner
{
	const int Warmups = 4;
	const int Pairs = 8;
	static readonly TimeSpan minimum = TimeSpan.FromMilliseconds(125);

	record Sample(string Case, int Pair, string Method, bool First, long Operations, double ElapsedMs, long Bytes);

	public static async Task Run(string path, int launch)
	{
		List<Sample> samples = [];
		// Tiered JIT and TestServer startup initially affect several seconds of requests.
		await Prime(HttpPipelineBenchmarks.Scenario.PlainText, TimeSpan.FromSeconds(5));
		await Prime(HttpPipelineBenchmarks.Scenario.JsonPost, TimeSpan.FromSeconds(3));

		var cases = Enum.GetValues<HttpPipelineBenchmarks.Scenario>();
		foreach (var scenario in launch % 2 == 0 ? cases.Reverse() : cases)
		{
			var fixture = new HttpPipelineBenchmarks { Case = scenario };
			await fixture.Setup();
			try
			{
				await Compare(scenario.ToString(), fixture.Standard, fixture.SourceGenerator);
				if (scenario == HttpPipelineBenchmarks.Scenario.Scoped)
					await fixture.CompareScoped(Compare);
			}
			finally
			{
				await fixture.Cleanup();
			}
		}

		await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new
		{
			Runtime = Environment.Version.ToString(), Launch = launch, Warmups, Pairs,
			MinimumMs = minimum.TotalMilliseconds, Samples = samples
		}));

		static async Task Prime(HttpPipelineBenchmarks.Scenario scenario, TimeSpan duration)
		{
			var fixture = new HttpPipelineBenchmarks { Case = scenario };
			await fixture.Setup();
			try
			{
				long start = Stopwatch.GetTimestamp();
				do
				{
					await fixture.Standard();
					await fixture.SourceGenerator();
				} while (Stopwatch.GetElapsedTime(start) < duration);
			}
			finally
			{
				await fixture.Cleanup();
			}
		}

		async Task Compare(string name, Func<Task> standard, Func<Task> generated)
		{
			Console.WriteLine($"Launch {launch}: {name}");
			for (int pair = -Warmups; pair < Pairs; pair++)
			{
				bool standardFirst = (launch + pair) % 2 == 0;
				await Batch(standardFirst, true);
				await Batch(!standardFirst, false);

				async Task Batch(bool inline, bool first)
				{
					Func<Task> run = inline ? standard : generated;
					long operations = 0;
					// TestServer continuations can allocate on other threads.
					long before = GC.GetTotalAllocatedBytes(precise: true);
					long start = Stopwatch.GetTimestamp();
					TimeSpan elapsed;
					do
					{
						for (int i = 0; i < 64; i++)
							await run();
						operations += 64;
						elapsed = Stopwatch.GetElapsedTime(start);
					} while (elapsed < minimum);
					long bytes = GC.GetTotalAllocatedBytes(precise: true) - before;
					if (pair >= 0)
						samples.Add(new(name, pair, inline ? "Standard" : "SourceGenerator", first, operations, elapsed.TotalMilliseconds, bytes));
				}
			}
		}
	}
}
