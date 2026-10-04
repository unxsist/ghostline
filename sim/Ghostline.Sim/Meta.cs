namespace Ghostline.Sim;

/**
 * What survives the loop: the facts you learned (the case board), how you've treated people (the
 * AI's two axes) and which of its lines the AI has already said. Never touches the baseline night.
 */
public sealed class Meta
{
	public int Loop { get; set; } = 1;
	public List<string> Known { get; } = [];
	/** Each AI line said, with when (a running count), so repeats pick the stalest line. */
	public Dictionary<string, int> Said { get; } = [];
	int _said;
	public HashSet<string> Firsts { get; } = [];
	public bool FootageFound { get; set; }

	/** Care vs use, violence vs ingenuity: tallies of tagged actions across every loop. */
	public int Care, Use, Violence, Ingenuity;

	public bool Knows(string fact) => Known.Contains(fact);

	public bool Learn(string fact)
	{
		if (Knows(fact)) return false;
		Known.Add(fact);
		return true;
	}

	/** True the first time `key` is seen across the whole game (for one-off AI lines). */
	public bool First(string key) => Firsts.Add(key);

	/** The band the AI is leaning toward on each axis, or null while it's undecided. */
	public string? CareBand => Care >= Use + 3 ? "care" : Use >= Care + 3 ? "use" : null;
	public string? ForceBand => Violence >= Ingenuity + 3 ? "violence" : Ingenuity >= Violence + 3 ? "ingenuity" : null;

	/**
	 * The AI's line for a trigger: lines for this loop, a matching band first, unsaid before said.
	 * `repeat` allows saying a line again when every candidate has been used (idle chatter, resets).
	 */
	public string? Say(WorldDef world, string trigger, bool repeat = false)
	{
		AiLineDef? pick = null;
		long best = long.MinValue;
		foreach (var l in world.AiLines)
		{
			if (l.Trigger != trigger || Loop < l.LoopMin || Loop > l.LoopMax) continue;
			if (l.Band != null && l.Band != CareBand && l.Band != ForceBand) continue;
			var said = Said.TryGetValue(l.Id, out var when);
			if (said && !repeat) continue;
			// unsaid beats said; a matching band beats none; a later-loop line beats a general one;
			// among said lines the stalest wins. File order breaks ties.
			long score = (said ? 0 : 1L << 40) + (l.Band != null ? 1L << 38 : 0) + ((long)l.LoopMin << 30) - (said ? when : 0);
			if (score > best)
			{
				best = score;
				pick = l;
			}
		}
		if (pick == null) return null;
		Said[pick.Id] = ++_said;
		return pick.Text;
	}
}
