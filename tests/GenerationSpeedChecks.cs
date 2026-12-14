using B240GTControl;
using System.Text.Json;

internal static class GenerationSpeedChecks
{
    public static void Run(Action<bool, string> check)
    {
        var origin = DateTimeOffset.UtcNow;
        var state = new SessionUsage("speed.jsonl");
        JsonElement Event(string type, object payload, double t) => JsonSerializer.SerializeToElement(new
            { timestamp = origin.AddSeconds(t), type, payload });
        void Start(string turn, double t) => state.Accept(Event("event_msg", new { type = "task_started", turn_id = turn }, t));
        void Timing(string kind, double start, double end, string turn = "one") => state.Accept(Event("event_msg", new
        {
            type = "item_completed", turn_id = turn, item = new { type = kind },
            started_at_ms = origin.AddSeconds(start).ToUnixTimeMilliseconds(), completed_at_ms = origin.AddSeconds(end).ToUnixTimeMilliseconds()
        }, end));
        void Usage(string response, long output, long cumulative, double t, string turn = "one") => state.Accept(Event("token_usage_record", new
        {
            response_id = response, turn_id = turn, usage = new { output_tokens = output },
            turn_token_usage = new { total_tokens = cumulative + 1000, output_tokens = cumulative },
            thread_token_usage = new { total_tokens = cumulative + 9000, output_tokens = cumulative }
        }, t));
        Start("one", 0);
        Timing("Reasoning", 10, 12);
        state.Accept(Event("response_item", new { type = "function_call", name = "tool", call_id = "t1" }, 14));
        Timing("CommandExecution", 14, 200);
        Usage("r1", 120, 120, 201);
        check(Math.Abs(state.AverageOutput(origin.AddSeconds(201))!.Value - 30) < .01, "Generation speed excludes first-token delay and tool execution");
        check(Math.Abs(state.AverageOutput(origin.AddDays(1))!.Value - 30) < .01, "Waiting does not make generation speed decay");
        Timing("Reasoning", 300, 302);
        Timing("AgentMessage", 303, 306);
        Usage("r2", 180, 300, 307);
        // 4s for r1 including argument generation, then 2s + 3s for r2.
        const double expectedRate = 300d / 9;
        check(Math.Abs(state.AverageOutput(origin.AddSeconds(400))!.Value - expectedRate) < .01, "Speed weights completed model segments and excludes gaps between responses");
        Usage("r2", 180, 300, 308);
        check(Math.Abs(state.AverageOutput(origin.AddSeconds(400))!.Value - expectedRate) < .01, "Repeated response usage is not counted twice");
        Timing("Reasoning", 400, 402, "other");
        Usage("foreign", 10000, 10000, 403, "other");
        check(Math.Abs(state.AverageOutput(origin.AddSeconds(404))!.Value - expectedRate) < .01, "Other turns cannot change the speed estimate");
        Usage("missing", 999, 1299, 450);
        check(Math.Abs(state.AverageOutput(origin.AddSeconds(451))!.Value - expectedRate) < .01, "Unmatched output counts do not inflate a timed sample");
        state.Accept(Event("event_msg", new { type = "task_complete", turn_id = "one" }, 500));
        check(Math.Abs(state.AverageOutput(origin.AddDays(1))!.Value - expectedRate) < .01, "Final estimate is retained after task completion");
        Start("spaced", 510);
        Timing("Reasoning", 511, 512, "spaced");
        Timing("AgentMessage", 532, 533, "spaced");
        Usage("separated", 110, 110, 534, "spaced");
        check(Math.Abs(state.AverageOutput(origin.AddSeconds(535))!.Value - 55) < .01, "Disjoint segments exclude a 20-second gap");
        Start("overlap", 540);
        Timing("Reasoning", 541, 543, "overlap");
        Timing("AgentMessage", 542, 544, "overlap");
        Usage("combined", 60, 60, 545, "overlap");
        check(Math.Abs(state.AverageOutput(origin.AddSeconds(546))!.Value - 20) < .01, "Overlapping model intervals are counted once");
        Start("two", 600);
        check(state.AverageOutput(origin.AddSeconds(601)) is null, "New turn clears the prior speed");
        Timing("CommandExecution", 602, 610, "two");
        Usage("tool-only", 40, 40, 611, "two");
        check(state.AverageOutput(origin.AddSeconds(612)) is null, "Tool timing cannot substitute for model timing");
        Timing("Reasoning", 620, 620, "two");
        Usage("zero-duration", 40, 80, 621, "two");
        check(state.AverageOutput(origin.AddSeconds(622)) is null, "Zero-duration segments cannot yield infinite speed");
        Timing("AgentMessage", 630, 632, "two");
        Usage("message", 100, 180, 633, "two");
        check(Math.Abs(state.AverageOutput(origin.AddSeconds(700))!.Value - 50) < .01, "Visible response timing works without reasoning events");
    }
}
