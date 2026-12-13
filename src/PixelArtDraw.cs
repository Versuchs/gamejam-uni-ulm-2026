using Godot;

/// <summary>
/// Retro integer-snapped pixel-art drawing primitives for CanvasItem._Draw().
/// Replaces smooth anti-aliased vector circles/arcs/lines with crisp stepped pixel blocks
/// so every attack, beam, shield, thought bubble, and death effect matches the pixel-art style!
/// </summary>
public static class PixelArtDraw
{
	public static Vector2 Snap(Vector2 v, float px = 2.0f)
	{
		return new Vector2(Mathf.Floor(v.X / px) * px, Mathf.Floor(v.Y / px) * px);
	}

	public static void Plot(CanvasItem item, float x, float y, Color color, float px = 2.0f)
	{
		float sx = Mathf.Floor(x / px) * px;
		float sy = Mathf.Floor(y / px) * px;
		item.DrawRect(new Rect2(sx, sy, px, px), color, true);
	}

	/// <summary>
	/// Crisp pixel-grid box with fill + 1-pixel-unit outer border (no anti-aliased smoothing).
	/// </summary>
	public static void PixelBox(CanvasItem item, Rect2 rect, Color fill, Color border, float px = 1.0f)
	{
		float x = Mathf.Floor(rect.Position.X / px) * px;
		float y = Mathf.Floor(rect.Position.Y / px) * px;
		float w = Mathf.Max(px * 2.0f, Mathf.Floor(rect.Size.X / px) * px);
		float h = Mathf.Max(px * 2.0f, Mathf.Floor(rect.Size.Y / px) * px);

		item.DrawRect(new Rect2(x + px, y + px, w - px * 2.0f, h - px * 2.0f), fill, true);
		item.DrawRect(new Rect2(x, y, w, px), border, true);
		item.DrawRect(new Rect2(x, y + h - px, w, px), border, true);
		item.DrawRect(new Rect2(x, y, px, h), border, true);
		item.DrawRect(new Rect2(x + w - px, y, px, h), border, true);
	}

	/// <summary>
	/// Horizontal scanline-filled stepped pixel circle (fast & crisp!).
	/// </summary>
	public static void PixelCircle(CanvasItem item, Vector2 center, float radius, Color color, float px = 2.0f)
	{
		if (radius <= 0.5f)
		{
			return;
		}
		int rCells = Mathf.Max(1, Mathf.RoundToInt(radius / px));
		float cx = Mathf.Floor(center.X / px) * px;
		float cy = Mathf.Floor(center.Y / px) * px;

		for (int dy = -rCells; dy <= rCells; dy++)
		{
			float rem = rCells * rCells - dy * dy;
			if (rem < 0.0f)
			{
				continue;
			}
			int dx = Mathf.FloorToInt(Mathf.Sqrt(rem));
			item.DrawRect(new Rect2(cx - dx * px, cy + dy * px, (dx * 2 + 1) * px, px), color, true);
		}
	}

	/// <summary>
	/// Stepped pixel ellipse (great for pixel-art ground shadows & glowing portals!).
	/// </summary>
	public static void PixelEllipse(CanvasItem item, Vector2 center, float rx, float ry, Color color, float px = 2.0f)
	{
		int rxCells = Mathf.Max(1, Mathf.RoundToInt(rx / px));
		int ryCells = Mathf.Max(1, Mathf.RoundToInt(ry / px));
		float cx = Mathf.Floor(center.X / px) * px;
		float cy = Mathf.Floor(center.Y / px) * px;

		for (int dy = -ryCells; dy <= ryCells; dy++)
		{
			float ny = (float)dy / Mathf.Max(1, ryCells);
			float inside = 1.0f - ny * ny;
			if (inside < 0.0f)
			{
				continue;
			}
			int dx = Mathf.FloorToInt(Mathf.Sqrt(inside) * rxCells);
			item.DrawRect(new Rect2(cx - dx * px, cy + dy * px, (dx * 2 + 1) * px, px), color, true);
		}
	}

	/// <summary>
	/// Stepped pixel-art ring / arc plotted on a strict pixel grid.
	/// </summary>
	public static void PixelArc(CanvasItem item, Vector2 center, float radius, float startAngle, float endAngle, Color color, float px = 2.0f)
	{
		if (radius <= 0.5f)
		{
			return;
		}
		float arcSpan = Mathf.Abs(endAngle - startAngle);
		int steps = Mathf.Clamp(Mathf.CeilToInt((radius * arcSpan) / Mathf.Max(1.0f, px * 0.9f)), 8, 96);
		int lastGx = int.MinValue;
		int lastGy = int.MinValue;

		for (int i = 0; i <= steps; i++)
		{
			float t = (float)i / steps;
			float a = Mathf.Lerp(startAngle, endAngle, t);
			float wx = center.X + Mathf.Cos(a) * radius;
			float wy = center.Y + Mathf.Sin(a) * radius;
			int gx = Mathf.FloorToInt(wx / px);
			int gy = Mathf.FloorToInt(wy / px);
			if (gx == lastGx && gy == lastGy)
			{
				continue;
			}
			lastGx = gx;
			lastGy = gy;
			item.DrawRect(new Rect2(gx * px, gy * px, px, px), color, true);
		}
	}

	public static void PixelRing(CanvasItem item, Vector2 center, float radius, Color color, float px = 2.0f)
	{
		PixelArc(item, center, radius, 0.0f, Mathf.Tau, color, px);
	}

	/// <summary>
	/// Bresenham-stepped pixel line (supports optional dash spacing for aim lines & beams!).
	/// </summary>
	public static void PixelLine(CanvasItem item, Vector2 from, Vector2 to, Color color, float px = 2.0f, int dashEvery = 0)
	{
		int x0 = Mathf.FloorToInt(from.X / px);
		int y0 = Mathf.FloorToInt(from.Y / px);
		int x1 = Mathf.FloorToInt(to.X / px);
		int y1 = Mathf.FloorToInt(to.Y / px);

		int dx = Mathf.Abs(x1 - x0);
		int dy = Mathf.Abs(y1 - y0);
		int sx = x0 < x1 ? 1 : -1;
		int sy = y0 < y1 ? 1 : -1;
		int err = dx - dy;

		int step = 0;
		int guard = 0;
		while (guard++ < 360)
		{
			if (dashEvery <= 0 || (step / dashEvery) % 2 == 0)
			{
				item.DrawRect(new Rect2(x0 * px, y0 * px, px, px), color, true);
			}
			if (x0 == x1 && y0 == y1)
			{
				break;
			}
			int e2 = err * 2;
			if (e2 > -dy)
			{
				err -= dy;
				x0 += sx;
			}
			if (e2 < dx)
			{
				err += dx;
				y0 += sy;
			}
			step++;
		}
	}

	/// <summary>
	/// Pixel-art thick laser beam (stepped outer glow + core along Bresenham spine).
	/// </summary>
	public static void PixelBeam(CanvasItem item, Vector2 from, Vector2 to, Color outerCol, Color coreCol, float px = 2.0f)
	{
		Vector2 dir = (to - from).Normalized();
		Vector2 perp = new Vector2(-dir.Y, dir.X) * px;
		PixelLine(item, from + perp, to + perp, outerCol, px);
		PixelLine(item, from - perp, to - perp, outerCol, px);
		PixelLine(item, from, to, coreCol, px);
	}

	/// <summary>
	/// Crisp pixel-art "+" spark / glint star.
	/// </summary>
	public static void PixelCrossSpark(CanvasItem item, Vector2 center, int armCells, Color color, Color coreColor, float px = 2.0f)
	{
		float cx = Mathf.Floor(center.X / px) * px;
		float cy = Mathf.Floor(center.Y / px) * px;
		item.DrawRect(new Rect2(cx - armCells * px, cy, (armCells * 2 + 1) * px, px), color, true);
		item.DrawRect(new Rect2(cx, cy - armCells * px, px, (armCells * 2 + 1) * px), color, true);
		item.DrawRect(new Rect2(cx, cy, px, px), coreColor, true);
	}
}
