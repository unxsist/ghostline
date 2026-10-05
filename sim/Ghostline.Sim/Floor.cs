using Ghostline.Core;

namespace Ghostline.Sim;

/**
 * One floor of the arcology: a grid of tiles parsed from the ASCII map, rooms flood-filled from
 * their seeds, props stamped in as blockers, plus line of sight and A* over it. All integer.
 */
public sealed class Floor
{
	public int W { get; }
	public int H { get; }
	readonly Tile[] _tiles;
	readonly short[] _room;      // room index per cell, -1 for none (walls, doors, thresholds)
	readonly bool[] _propBlock;  // cells a prop stands on
	readonly short[] _door;      // locked door index per cell, -1 for none

	public Floor(string[] map)
	{
		H = map.Length;
		W = map[0].Length;
		_tiles = new Tile[W * H];
		_room = new short[W * H];
		_propBlock = new bool[W * H];
		_door = new short[W * H];
		Array.Fill(_room, (short)-1);
		Array.Fill(_door, (short)-1);
		for (var y = 0; y < H; y++)
		{
			if (map[y].Length != W) throw new FormatException($"map row {y} is {map[y].Length} wide, expected {W}");
			for (var x = 0; x < W; x++)
				_tiles[y * W + x] = map[y][x] switch
				{
					'#' => Tile.Wall,
					'w' => Tile.Window,
					'.' => Tile.Floor,
					',' => Tile.Threshold,
					'+' => Tile.Door,
					'D' => Tile.LockedDoor,
					'=' => Tile.Glass,
					'V' => Tile.Void,
					'b' => Tile.Bridge,
					'E' => Tile.Elevator,
					'S' => Tile.Stairs,
					var c => throw new FormatException($"unknown map character '{c}' at ({x},{y})"),
				};
		}
	}

	public bool In(Cell c) => c.X >= 0 && c.Y >= 0 && c.X < W && c.Y < H;
	public Tile this[Cell c] => In(c) ? _tiles[c.Y * W + c.X] : Tile.Wall;
	public int RoomAt(Cell c) => In(c) ? _room[c.Y * W + c.X] : -1;
	public int DoorAt(Cell c) => In(c) ? _door[c.Y * W + c.X] : -1;
	public bool PropAt(Cell c) => In(c) && _propBlock[c.Y * W + c.X];

	/** Tiles a person can stand on (ignoring props and locks). */
	public static bool Walkable(Tile t) => t is Tile.Floor or Tile.Threshold or Tile.Door or Tile.LockedDoor or Tile.Bridge or Tile.Stairs;

	/** Tiles that stop a line of sight. Glass, the void and the bridge don't. */
	public static bool BlocksSight(Tile t) => t is Tile.Wall or Tile.Window or Tile.LockedDoor or Tile.Elevator;

	public bool Open(Cell c) => Walkable(this[c]) && !PropAt(c);

	internal void FloodRooms(RoomDef[] rooms)
	{
		var q = new Queue<Cell>();
		foreach (var r in rooms)
		{
			if (!Walkable(this[r.Seed])) throw new FormatException($"room {r.Id}: seed {r.Seed} is not a floor cell");
			q.Enqueue(r.Seed);
			_room[r.Seed.Y * W + r.Seed.X] = (short)r.Index;
			while (q.Count > 0)
			{
				var c = q.Dequeue();
				for (var d = 0; d < 8; d += 2)
				{
					var n = c + ((Dir8)d).Step();
					if (!In(n)) continue;
					var t = this[n];
					if (t is not (Tile.Floor or Tile.Bridge or Tile.Stairs)) continue;
					var i = n.Y * W + n.X;
					if (_room[i] == r.Index) continue;
					if (_room[i] >= 0) throw new FormatException($"rooms {rooms[_room[i]].Id} and {r.Id} touch at {n}: add a door or threshold");
					_room[i] = (short)r.Index;
					q.Enqueue(n);
				}
			}
		}
	}

	internal void StampProp(PropDef p)
	{
		if (p.Kind.Wall || !p.Kind.Blocks) return;
		for (var dy = 0; dy < p.Kind.H; dy++)
			for (var dx = 0; dx < p.Kind.W; dx++)
			{
				var c = new Cell(p.At.X + dx, p.At.Y + dy);
				if (!In(c) || this[c] is not (Tile.Floor or Tile.Bridge)) throw new FormatException($"prop {p.Kind.Id} at {p.At}: cell {c} is not open floor");
				_propBlock[c.Y * W + c.X] = true;
			}
	}

	internal void MarkDoor(DoorDef d)
	{
		if (this[d.At] != Tile.LockedDoor) throw new FormatException($"door {d.Id}: {d.At} is not a 'D' cell");
		_door[d.At.Y * W + d.At.X] = (short)d.Index;
	}

	/**
	 * Line of sight between two cells: Bresenham from a to b, blocked by any cell in between that
	 * blocks sight (the end cells themselves don't count, so a camera on a wall sees out).
	 * `openDoors` lets a locked door that is open right now pass sight.
	 */
	public bool Sees(Cell a, Cell b, Func<Cell, bool>? openDoor = null) =>
		Line(a, b, c => this[c] is var t && (!BlocksSight(t) || (t == Tile.LockedDoor && openDoor != null && openDoor(c))));

	/** Whether every cell strictly between a and b (Bresenham, as for sight) passes `clear`. */
	public bool Line(Cell a, Cell b, Func<Cell, bool> clear)
	{
		int x0 = a.X, y0 = a.Y, x1 = b.X, y1 = b.Y;
		int dx = Math.Abs(x1 - x0), dy = -Math.Abs(y1 - y0);
		int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
		var err = dx + dy;
		while (true)
		{
			if (x0 == x1 && y0 == y1) return true;
			var e2 = 2 * err;
			if (e2 >= dy) { err += dy; x0 += sx; }
			if (e2 <= dx) { err += dx; y0 += sy; }
			if (x0 == x1 && y0 == y1) return true;
			if (!clear(new Cell(x0, y0))) return false;
		}
	}

	/**
	 * A* over the grid, 8-connected without cutting corners, integer costs 10/14. `pass` decides
	 * whether a cell may be entered (locks, keycards). Ties break on the cell index, so the same
	 * request always finds the same path. Returns the cells after `from`, ending at `to`.
	 */
	public List<Cell>? Path(Cell from, Cell to, Func<Cell, bool> pass)
	{
		if (from == to) return [];
		if (!In(to) || !pass(to)) return null;
		var n = W * H;
		var g = new int[n];
		var came = new int[n];
		var closed = new bool[n];
		Array.Fill(g, int.MaxValue);
		Array.Fill(came, -1);
		var open = new PriorityQueue<int, long>();
		int Idx(Cell c) => c.Y * W + c.X;
		int H8(Cell c)
		{
			int ax = Math.Abs(c.X - to.X), ay = Math.Abs(c.Y - to.Y);
			return 10 * Math.Max(ax, ay) + 4 * Math.Min(ax, ay);
		}
		var s = Idx(from);
		g[s] = 0;
		open.Enqueue(s, (long)H8(from) << 32 | (uint)s);
		var goal = Idx(to);
		while (open.Count > 0)
		{
			var i = open.Dequeue();
			if (closed[i]) continue;
			if (i == goal) break;
			closed[i] = true;
			var c = new Cell(i % W, i / W);
			for (var d = 0; d < 8; d++)
			{
				var step = ((Dir8)d).Step();
				var nc = c + step;
				if (!In(nc) || !pass(nc)) continue;
				var diagonal = step.X != 0 && step.Y != 0;
				if (diagonal && (!pass(new Cell(c.X + step.X, c.Y)) || !pass(new Cell(c.X, c.Y + step.Y)))) continue;
				var ni = Idx(nc);
				var ng = g[i] + (diagonal ? 14 : 10);
				if (ng >= g[ni]) continue;
				g[ni] = ng;
				came[ni] = i;
				open.Enqueue(ni, (long)(ng + H8(nc)) << 32 | (uint)ni);
			}
		}
		if (came[goal] < 0) return null;
		var path = new List<Cell>();
		for (var i = goal; i != s; i = came[i]) path.Add(new Cell(i % W, i / W));
		path.Reverse();
		return path;
	}

	/** Every open cell of a room, in row order. */
	public List<Cell> RoomCells(int room)
	{
		var list = new List<Cell>();
		for (var y = 0; y < H; y++)
			for (var x = 0; x < W; x++)
			{
				var c = new Cell(x, y);
				if (_room[y * W + x] == room && Open(c)) list.Add(c);
			}
		return list;
	}
}
