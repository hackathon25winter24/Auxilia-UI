using System;
using System.Collections.Generic;
using System.Linq;

namespace Auxilia.Battle
{
    public readonly struct Cell : IEquatable<Cell>
    {
        public readonly int X, Y;
        public Cell(int x, int y) { X = x; Y = y; }
        public bool Equals(Cell other) => other.X == X && other.Y == Y;
        public override bool Equals(object other) => other is Cell cell && Equals(cell);
        public override int GetHashCode() => (X * 397) ^ Y;
        public bool IsDirection => Math.Abs(X) + Math.Abs(Y) == 1;
    }

    public static class AttackPattern
    {
        public static IReadOnlyList<Cell> Project(Cell origin, IEnumerable<Cell> offsets, Cell facing, int width, int height)
        {
            var cells = new List<Cell>();
            foreach (var offset in offsets)
            {
                int x = origin.X + offset.X * facing.X - offset.Y * facing.Y;
                int y = origin.Y + offset.X * facing.Y + offset.Y * facing.X;
                if (x >= 0 && x < width && y >= 0 && y < height) cells.Add(new Cell(x, y));
            }
            return cells.AsReadOnly();
        }
    }
}
