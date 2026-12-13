using Godot;

/// <summary>Provides integer-snapped pixel-art drawing primitives for CanvasItem rendering.</summary>
public static class PixelArtDraw
{
	/// <summary>Snaps a 2D vector down to the nearest pixel grid cell.</summary>
	/// <param name="v">The position vector to snap.</param>
	/// <param name="px">The pixel grid cell size.</param>
	/// <returns>The grid-aligned position vector.</returns>
	public static Vector2 Snap(Vector2 v, float px = 2.0f)
	{
		return new Vector2(Mathf.Floor(v.X / px) * px, Mathf.Floor(v.Y / px) * px);
	}

	/// <summary>Draws a single grid-snapped pixel block on the target canvas item.</summary>
	/// <param name="item">The canvas item to draw onto.</param>
	/// <param name="x">The horizontal coordinate.</param>
	/// <param name="y">The vertical coordinate.</param>
	/// <param name="color">The fill color of the pixel block.</param>
	/// <param name="px">The pixel grid cell size.</param>
	public static void Plot(CanvasItem item, float x, float y, Color color, float px = 2.0f)
	{
		float sx = Mathf.Floor(x / px) * px;
		float sy = Mathf.Floor(y / px) * px;
		item.DrawRect(new Rect2(sx, sy, px, px), color, true);
	}

	/// <summary>Draws a grid-snapped filled rectangle with a one-cell outer border.</summary>
	/// <param name="item">The canvas item to draw onto.</param>
	/// <param name="rect">The bounding rectangle of the box.</param>
	/// <param name="fill">The interior fill color.</param>
	/// <param name="border">The border color.</param>
	/// <param name="px">The pixel grid cell size.</param>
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

	/// <summary>Draws a filled stepped pixel circle using horizontal scanlines.</summary>
	/// <param name="item">The canvas item to draw onto.</param>
	/// <param name="center">The center position of the circle.</param>
	/// <param name="radius">The radius of the circle.</param>
	/// <param name="color">The fill color.</param>
	/// <param name="px">The pixel grid cell size.</param>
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

	/// <summary>Draws a filled stepped pixel ellipse.</summary>
	/// <param name="item">The canvas item to draw onto.</param>
	/// <param name="center">The center position of the ellipse.</param>
	/// <param name="rx">The horizontal radius.</param>
	/// <param name="ry">The vertical radius.</param>
	/// <param name="color">The fill color.</param>
	/// <param name="px">The pixel grid cell size.</param>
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

	/// <summary>Draws a stepped pixel arc plotted on the pixel grid.</summary>
	/// <param name="item">The canvas item to draw onto.</param>
	/// <param name="center">The center position of the arc.</param>
	/// <param name="radius">The radius of the arc.</param>
	/// <param name="startAngle">The starting angle in radians.</param>
	/// <param name="endAngle">The ending angle in radians.</param>
	/// <param name="color">The stroke color.</param>
	/// <param name="px">The pixel grid cell size.</param>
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

	/// <summary>Draws a full circular stepped pixel ring.</summary>
	/// <param name="item">The canvas item to draw onto.</param>
	/// <param name="center">The center position of the ring.</param>
	/// <param name="radius">The radius of the ring.</param>
	/// <param name="color">The stroke color.</param>
	/// <param name="px">The pixel grid cell size.</param>
	public static void PixelRing(CanvasItem item, Vector2 center, float radius, Color color, float px = 2.0f)
	{
		PixelArc(item, center, radius, 0.0f, Mathf.Tau, color, px);
	}

	/// <summary>Draws a Bresenham-stepped pixel line with optional dash spacing.</summary>
	/// <param name="item">The canvas item to draw onto.</param>
	/// <param name="from">The starting point of the line.</param>
	/// <param name="to">The ending point of the line.</param>
	/// <param name="color">The line color.</param>
	/// <param name="px">The pixel grid cell size.</param>
	/// <param name="dashEvery">The dash interval in steps, or 0 for a solid line.</param>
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

	/// <summary>Draws a thick pixel-art beam with a bright core and outer edge glow.</summary>
	/// <param name="item">The canvas item to draw onto.</param>
	/// <param name="from">The starting point of the beam.</param>
	/// <param name="to">The ending point of the beam.</param>
	/// <param name="outerCol">The outer glow color.</param>
	/// <param name="coreCol">The inner core color.</param>
	/// <param name="px">The pixel grid cell size.</param>
	public static void PixelBeam(CanvasItem item, Vector2 from, Vector2 to, Color outerCol, Color coreCol, float px = 2.0f)
	{
		Vector2 dir = (to - from).Normalized();
		Vector2 perp = new Vector2(-dir.Y, dir.X) * px;
		PixelLine(item, from + perp, to + perp, outerCol, px);
		PixelLine(item, from - perp, to - perp, outerCol, px);
		PixelLine(item, from, to, coreCol, px);
	}

	/// <summary>Draws a pixel-art cross-shaped spark with a highlighted center cell.</summary>
	/// <param name="item">The canvas item to draw onto.</param>
	/// <param name="center">The center position of the spark.</param>
	/// <param name="armCells">The length of each cross arm in pixel cells.</param>
	/// <param name="color">The color of the spark arms.</param>
	/// <param name="coreColor">The color of the center pixel.</param>
	/// <param name="px">The pixel grid cell size.</param>
	public static void PixelCrossSpark(CanvasItem item, Vector2 center, int armCells, Color color, Color coreColor, float px = 2.0f)
	{
		float cx = Mathf.Floor(center.X / px) * px;
		float cy = Mathf.Floor(center.Y / px) * px;
		item.DrawRect(new Rect2(cx - armCells * px, cy, (armCells * 2 + 1) * px, px), color, true);
		item.DrawRect(new Rect2(cx, cy - armCells * px, px, (armCells * 2 + 1) * px), color, true);
		item.DrawRect(new Rect2(cx, cy, px, px), coreColor, true);
	}
}
