// Multiplayer race trophy board (2026-12): a small Mac-style window floating above the goal cube
// with the 1st / 2nd / 3rd finishers' colours and times (and your own place if you came later).
// Drawn in 1-bit Chicago 12 like the wrist map, coloured swatches for the players. It turns to
// face you and bends with curved space like the maze (Custom/MacUnlitTexture, curve amount 1).

using System.Collections.Generic;
using UnityEngine;

public class A3DTrophyBoard : MonoBehaviour {
  public struct Row {
    public int place;      // 1-based
    public string label;   // shown instead of "1st" etc. when set
    public Color color;
    public float seconds;
    public bool you;
  }

  const int W = 168, RowH = 18, TitleH = 20, Pad = 6;
  const float MetresPerPixel = 0.009f;

  Texture2D tex;
  Color32[] px;
  int texH;
  Material mat;
  GameObject quad;
  string lastKey = "";

  public static A3DTrophyBoard Create() {
    GameObject g = new GameObject("A3DTrophyBoard");
    DontDestroyOnLoad(g);
    return g.AddComponent<A3DTrophyBoard>();
  }

  void Awake() {
    quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
    quad.name = "Board";
    Destroy(quad.GetComponent<Collider>());
    quad.transform.SetParent(transform, false);
    Shader sh = Shader.Find("Custom/MacUnlitTexture");
    mat = new Material(sh != null ? sh : Shader.Find("Unlit/Texture"));
    if (mat.HasProperty("_A3DCurveAmount")) mat.SetFloat("_A3DCurveAmount", 1f);
    Renderer r = quad.GetComponent<Renderer>();
    r.sharedMaterial = mat;
    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    r.receiveShadows = false;
    r.localBounds = new Bounds(Vector3.zero, Vector3.one * 2000f); // curved space can move it far from its flat spot
    gameObject.SetActive(false);
  }

  void OnDestroy() {
    if (tex != null) Destroy(tex);
    if (mat != null) Destroy(mat);
  }

  // rows empty = hidden
  public void Show(List<Row> rows, Vector3 anchor, string title = "Trophies") {
    if (rows == null || rows.Count == 0) { if (gameObject.activeSelf) gameObject.SetActive(false); return; }
    string key = title + "|";
    foreach (Row r in rows) key += r.label + r.place + ":" + r.seconds.ToString("F1") + ":" + ColorUtility.ToHtmlStringRGB(r.color) + (r.you ? "y" : "") + ";";
    if (key != lastKey) { lastKey = key; Redraw(rows, title); }
    float hM = texH * MetresPerPixel;
    transform.position = anchor + Vector3.up * (0.2f + hM * 0.5f);
    if (!gameObject.activeSelf) gameObject.SetActive(true);
  }

  public void Hide() {
    if (gameObject.activeSelf) gameObject.SetActive(false);
  }

  void LateUpdate() {
    Camera cam = Camera.main;
    if (cam == null) return;
    Vector3 d = transform.position - cam.transform.position;
    d.y = 0f;
    if (d.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
  }

  // ---------- drawing (y = 0 at the top) ----------

  void Redraw(List<Row> rows, string title) {
    int h = TitleH + 4 + rows.Count * RowH + Pad;
    if (tex == null || texH != h) {
      if (tex != null) Destroy(tex);
      texH = h;
      tex = new Texture2D(W, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
      px = new Color32[W * h];
      mat.mainTexture = tex;
      quad.transform.localScale = new Vector3(W * MetresPerPixel, h * MetresPerPixel, 1f);
    }
    Color32 white = new Color32(255, 255, 255, 255), black = new Color32(0, 0, 0, 255);
    Fill(0, 0, W, h, white);
    // 2 px black frame
    Fill(0, 0, W, 2, black); Fill(0, h - 2, W, 2, black); Fill(0, 0, 2, h, black); Fill(W - 2, 0, 2, h, black);
    // pinstripe title bar with "Trophies"
    for (int y = 4; y < TitleH - 2; y += 2) Fill(4, y, W - 8, 1, black);
    Fill(0, TitleH, W, 2, black);
    int tw = Measure(title);
    int tx = (W - tw) / 2;
    Fill(tx - 6, 3, tw + 12, TitleH - 4, white);
    Text(tx, 3, title, black);

    for (int i = 0; i < rows.Count; i++) {
      Row r = rows[i];
      int y = TitleH + 4 + i * RowH;
      int x = 10;
      Text(x, y + 2, r.label ?? Ordinal(r.place), black);
      x += 34;
      Fill(x, y + 3, 14, 12, black);
      Fill(x + 1, y + 4, 12, 10, r.color);
      x += 22;
      Text(x, y + 2, FormatTime(r.seconds), black);
      if (r.you) Text(W - 10 - Measure("You"), y + 2, "You", black);
    }

    // texture rows go bottom-up
    Color32[] flipped = new Color32[px.Length];
    for (int y = 0; y < h; y++) System.Array.Copy(px, y * W, flipped, (h - 1 - y) * W, W);
    tex.SetPixels32(flipped);
    tex.Apply();
  }

  static string Ordinal(int n) {
    if (n % 100 >= 11 && n % 100 <= 13) return n + "th";
    switch (n % 10) { case 1: return n + "st"; case 2: return n + "nd"; case 3: return n + "rd"; }
    return n + "th";
  }

  public static string FormatTime(float seconds) {
    if (seconds < 0) seconds = 0;
    int m = Mathf.FloorToInt(seconds / 60f);
    float s = seconds - m * 60f;
    return m + ":" + s.ToString("00.0", System.Globalization.CultureInfo.InvariantCulture);
  }

  void Fill(int x, int y, int w, int h, Color32 c) {
    for (int yy = Mathf.Max(0, y); yy < Mathf.Min(texH, y + h); yy++)
      for (int xx = Mathf.Max(0, x); xx < Mathf.Min(W, x + w); xx++)
        px[yy * W + xx] = c;
  }

  static bool Glyph(char ch, out ChicagoBitmapFont12.Glyph g) {
    if (ChicagoBitmapFont12.Glyphs.TryGetValue(ch, out g)) return true;
    return ChicagoBitmapFont12.Glyphs.TryGetValue(char.ToUpperInvariant(ch), out g);
  }

  static int Measure(string t) {
    int w = 0;
    foreach (char ch in t) w += Glyph(ch, out var g) ? g.advance : 8;
    return w;
  }

  // y = top of a 14 px text box (as on the wrist map)
  void Text(int x, int y, string t, Color32 c) {
    int top = y + 11 - ChicagoBitmapFont12.BASELINE_ROW;
    foreach (char ch in t) {
      if (!Glyph(ch, out var g)) { x += 8; continue; }
      for (int ry = 0; ry < g.rows.Length; ry++) {
        string row = g.rows[ry];
        for (int rx = 0; rx < row.Length; rx++) {
          if (row[rx] != '#') continue;
          int xx = x + rx, yy = top + ry;
          if (xx >= 0 && xx < W && yy >= 0 && yy < texH) px[yy * W + xx] = c;
        }
      }
      x += g.advance;
    }
  }
}
