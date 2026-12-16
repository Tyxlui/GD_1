using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// Два цикла:
///   верхний  — 12 уровней по 4 задачи -> GAME OVER
///   основной — Задача: выдача фигур -> решение жестами -> верно/неверно -> следующая
public class PentoGame : MonoBehaviour
{
    // ================= НАСТРОЙКИ БАЛАНСА =================
    public float taskTimeLimit = 40f;     // это базовое время для решения
    public float extraTimePerPiece = 7f;  // дополнительное время за каждую фигуру сверх двух
    public int stepK = 4;                 // каждые 4 задачи добавляется одна фигура, максимум 12
    public int pointsPerPiece = 50;       // очки за фигуру
    public float bonusPerSecond = 5f;     // бонус за каждую оставшуюся секунду
    public float okFeedbackTime = 1.4f;   // время показа экрана ВЕРНО
    public float failFeedbackTime = 3.2f; // время показа экрана ВЕРНО + правильное решение
    // вероятность, что фигура выдана уже в «правильной» ориентации:
    // p = clamp(0.8 - 0.12*(L-1), 0.1, 0.8), где L — номер основной задачи

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot() { new GameObject("PentoGame").AddComponent<PentoGame>(); }

    // ================= ТИПЫ =================
    enum State { Menu, Playing, Feedback, LevelDone, GameOver }
    enum Cmd { None, Start, Skip, NextLevel, Restart }

    struct Style { public Color bg, board, text; public float sat, val, fill; }
    class LevelCfg { public int tasks; public int[] pool; public Style style; }
    class TaskLog { public int level, task, pieces, taps, drags; public float time; public string result; }

    class Piece
    {
        public int def, rot, solRot;
        public Vector2Int solAnchor;
        public Vector2Int[] cells;
        public int w, h;
        public bool placed;
        public Vector2Int anchor;
        public Transform t;
        public SpriteRenderer[] quads;
        public Vector3 targetPos, homePos;
        public float targetScale, homeScale;
    }

    static readonly string[] Scold = { "Мимо!", "Не получилось!", "Надо внимательнее!", "Ай-ай-ай..." };
    static readonly Vector2Int[] Jiggle =
    {
        new Vector2Int(0,0), new Vector2Int(1,0), new Vector2Int(-1,0), new Vector2Int(0,1), new Vector2Int(0,-1),
        new Vector2Int(1,1), new Vector2Int(-1,1), new Vector2Int(1,-1), new Vector2Int(-1,-1)
    };

    State state = State.Menu;
    Cmd cmd = Cmd.None;
    Camera cam;
    Sprite sq;
    System.Random rng = new System.Random();
    LevelCfg[] levels;

    int levelIdx, taskIdx, mainCounter, score, pents;
    int walletPents, bestScore, unlockedLevel = 1;
    const string WalletKey = "Pento_WalletPents";
    const string BestScoreKey = "Pento_BestScore";
    const string UnlockedLevelKey = "Pento_UnlockedLevel";
    float taskStart, stateTimer, timeLeft, currentTaskTimeLimit;
    int taps, drags;
    string feedbackTitle = "", feedbackSub = "";
    bool feedbackOk;
    bool trainingMode;
    List<TaskLog> log = new List<TaskLog>();

    // текущая задача
    GameObject taskRoot;
    HashSet<Vector2Int> board;
    Dictionary<Vector2Int, Piece> occ;
    List<Piece> pieces;
    List<SpriteRenderer> ghost;
    float cs, tcs, worldW, worldH;   // размер клетки на поле / в лотке
    Vector2 boardOrigin;

    // жесты
    Piece grabbed;
    bool dragging;
    Vector2 downPx;
    Vector3 dragOffset;

    // СТАРТ
    void Awake()
    {
        Application.targetFrameRate = 60;
        Screen.orientation = ScreenOrientation.Portrait;
        LoadProgress();

        var tex = new Texture2D(1, 1);
        tex.SetPixel(0, 0, Color.white);
        tex.Apply();
        sq = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);

        cam = Camera.main;
        if (cam == null)
        {
            var g = new GameObject("Main Camera");
            g.tag = "MainCamera";
            cam = g.AddComponent<Camera>();
        }
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.transform.position = new Vector3(0, 0, -10);
        cam.transform.rotation = Quaternion.identity;

        // 12 уровней по 4 задачи. На каждом следующем уровне пул фигур расширяется.
        // Число фигур растёт постепенно: от 2 на первом уровне до 12 на последующих.
        levels = new LevelCfg[12];
        for (int i = 0; i < levels.Length; i++)
        {
            int poolSize = Mathf.Min(12, 3 + i);
            int[] pool = new int[poolSize];
            for (int j = 0; j < poolSize; j++) pool[j] = j;

            bool dark = (i % 2) == 1;
            levels[i] = new LevelCfg
            {
                tasks = 4,
                pool = pool,
                style = dark
                    ? new Style { bg = new Color(.07f, .09f, .18f), board = new Color(.20f, .24f, .40f),
                                  text = Color.white, sat = .9f, val = 1f, fill = .94f }
                    : new Style { bg = new Color(.93f, .93f, .93f), board = new Color(.78f, .78f, .78f),
                                  text = new Color(.1f, .1f, .1f), sat = .65f, val = .9f, fill = .86f }
            };
        }

        ApplyCameraLayout();
        cam.backgroundColor = levels[0].style.bg;
    }

    void ApplyCameraLayout()
    {
        float aspect = (float)Screen.width / Screen.height;
        float size = Mathf.Max(17f / 2f, 10f / aspect / 2f); // всегда влезает 10 x 17 world units
        cam.orthographicSize = size;
        worldH = size * 2f;
        worldW = worldH * aspect;
    }

    // ================= СОХРАНЕНИЕ ПРОГРЕССА =================
    void LoadProgress()
    {
        walletPents = PlayerPrefs.GetInt(WalletKey, 0);
        bestScore = PlayerPrefs.GetInt(BestScoreKey, 0);
        unlockedLevel = Mathf.Max(1, PlayerPrefs.GetInt(UnlockedLevelKey, 1));
    }

    void SaveProgress()
    {
        PlayerPrefs.SetInt(WalletKey, walletPents);
        PlayerPrefs.SetInt(BestScoreKey, bestScore);
        PlayerPrefs.SetInt(UnlockedLevelKey, unlockedLevel);
        PlayerPrefs.Save();
    }

    // циклы
    void StartGame()
    {
        trainingMode = false;
        levelIdx = 0; taskIdx = 0; mainCounter = 0; score = 0; pents = 0;
        log.Clear();
        StartTask();
    }

    // обучение
    void StartTraining()
    {
        trainingMode = true;
        levelIdx = 0; taskIdx = 0; mainCounter = 0; score = 0; pents = 0;
        log.Clear();
        StartTask();
    }

    // выход в главное меню из любого игрового состояния.
    void ReturnToMenu()
    {
        grabbed = null;
        dragging = false;
        HideGhost();
        if (taskRoot) Destroy(taskRoot);
        taskRoot = null;
        pieces = null;
        board = null;
        occ = null;
        state = State.Menu;
        trainingMode = false;
    }

    void ExitGame()
    {
        SaveProgress();
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    /// основной цикл
    void StartTask()
    {
        var cfg = levels[levelIdx];
        bool tutorial = trainingMode && levelIdx == 0 && taskIdx < 2;
        List<int> defs;
        float pCorrect;

        if (tutorial)
        {
            // задача 1: только X (научиться двигать); задача 2: только N (нужен поворот)
            defs = new List<int> { taskIdx == 0 ? Pentomino.IdxX : Pentomino.IdxN };
            pCorrect = 0f;
        }
        else
        {
            mainCounter++; // L — сквозной номер основной задачи
            int n = Mathf.Min(12, 2 + (mainCounter - 1) / Mathf.Max(1, stepK));
            var pool = new List<int>(cfg.pool);
            if (pool.Count < n) { pool.Clear(); for (int i = 0; i < 12; i++) pool.Add(i); }
            LevelGenerator.Shuffle(pool, rng);
            defs = pool.GetRange(0, n);
            pCorrect = Mathf.Clamp(0.8f - 0.12f * (mainCounter - 1), 0.1f, 0.8f);
        }

        var gen = LevelGenerator.Generate(defs, rng);

        // выдача фигур игроку: случайный порядок, ориентация = правильная с вероятностью pCorrect
        pieces = new List<Piece>();
        foreach (var s in gen.solution)
        {
            int rot;
            if (rng.NextDouble() < pCorrect) rot = s.rot;
            else
            {
                var opts = new List<int>();
                for (int r = 0; r < 4; r++) if (!Pentomino.SameShape(s.def, r, s.rot)) opts.Add(r);
                rot = opts.Count > 0 ? opts[rng.Next(opts.Count)] : s.rot;
            }
            pieces.Add(new Piece { def = s.def, rot = rot, solRot = s.rot, solAnchor = s.anchor });
        }
        LevelGenerator.Shuffle(pieces, rng);

        board = gen.board;
        occ = new Dictionary<Vector2Int, Piece>();

        // раскладка экрана
        ApplyCameraLayout();
        var style = cfg.style;
        cam.backgroundColor = style.bg;
        float W = Mathf.Min(worldW, 10f) - 0.6f;
        float top = worldH / 2f;
        float hud = 0.12f * worldH;
        float boardH = 0.50f * worldH;
        float trayH = worldH - hud - boardH;
        float boardCy = top - hud - boardH / 2f;
        float trayTop = top - hud - boardH;

        cs = Mathf.Min(W / gen.Width, (boardH - 0.4f) / gen.Height, 1.5f);
        boardOrigin = new Vector2(-gen.Width * cs / 2f, boardCy - gen.Height * cs / 2f);

        int cnt = pieces.Count;
        int cols = cnt <= 3 ? cnt : (cnt == 4 ? 2 : 3);
        int rows = Mathf.CeilToInt(cnt / (float)cols);
        float slotW = W / cols, slotH = (trayH - 0.4f) / rows;
        tcs = Mathf.Min(cs, slotW / 5.3f, slotH / 5.3f);

        // объекты
        if (taskRoot) Destroy(taskRoot);
        taskRoot = new GameObject("Task");

        foreach (var c in board)
            Quad(taskRoot.transform, CellCenter(c), cs * style.fill, style.board, 0);

        ghost = new List<SpriteRenderer>();
        for (int i = 0; i < 5; i++)
        {
            var g = Quad(taskRoot.transform, Vector3.zero, cs * style.fill, Color.white, 30);
            g.gameObject.SetActive(false);
            ghost.Add(g);
        }

        for (int i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            var go = new GameObject("Piece_" + Pentomino.Names[p.def]);
            go.transform.SetParent(taskRoot.transform, false);
            p.t = go.transform;
            var col = Color.HSVToRGB(p.def / 12f, style.sat, style.val);
            p.quads = new SpriteRenderer[5];
            for (int k = 0; k < 5; k++) p.quads[k] = Quad(p.t, Vector3.zero, style.fill, col, 10);
            Refresh(p);

            int cx = i % cols, cy = i / cols;
            p.homePos = new Vector3(-W / 2f + (cx + 0.5f) * slotW, trayTop - 0.2f - (cy + 0.5f) * slotH, 0f);
            p.homeScale = tcs;
            p.targetPos = p.homePos; p.targetScale = tcs;
            p.t.position = p.homePos;
            p.t.localScale = new Vector3(tcs, tcs, 1f);
        }

        grabbed = null; dragging = false;
        taps = 0; drags = 0;
        // время растёт вместе с количеством фигур. БОльше элементов — больше времени на сборку.
        currentTaskTimeLimit = trainingMode
            ? taskTimeLimit
            : taskTimeLimit + Mathf.Max(0, pieces.Count - 2) * extraTimePerPiece;
        
        // для задач с 8–12 фигурами удваиваем лимит времени.
        if (!trainingMode && pieces.Count >= 8)
            currentTaskTimeLimit *= 2f;
taskStart = Time.time;
        timeLeft = currentTaskTimeLimit;
        state = State.Playing;
    }

    void Win()
    {
        float t = Mathf.Min(currentTaskTimeLimit, Time.time - taskStart);
        int bonus = Mathf.RoundToInt(Mathf.Max(0f, currentTaskTimeLimit - t) * bonusPerSecond);
        int gained = pointsPerPiece * pieces.Count + bonus;
        score += gained;
        pents += pieces.Count;
        if (!trainingMode) walletPents += pieces.Count;
        if (score > bestScore) bestScore = score;
        SaveProgress();
        log.Add(new TaskLog { level = levelIdx + 1, task = taskIdx + 1, pieces = pieces.Count, time = t,
                              result = "solved", taps = taps, drags = drags });
        feedbackOk = true;
        feedbackTitle = "ВЕРНО!";
        feedbackSub = "+" + gained + " очков   +" + pieces.Count + " пент.";
        state = State.Feedback;
        stateTimer = okFeedbackTime;
    }

    void Fail(string reason, string result)
    {
        grabbed = null; dragging = false; HideGhost();
        float t = Mathf.Min(currentTaskTimeLimit, Time.time - taskStart);
        log.Add(new TaskLog { level = levelIdx + 1, task = taskIdx + 1, pieces = pieces.Count, time = t,
                              result = result, taps = taps, drags = drags });
        ShowSolution();
        feedbackOk = false;
        feedbackTitle = "НЕВЕРНО!";
        feedbackSub = reason + " " + Scold[rng.Next(Scold.Length)] + "\nВот как надо было:";
        state = State.Feedback;
        stateTimer = failFeedbackTime;
    }

    void AfterFeedback()
    {
        taskIdx++;
        if (trainingMode && taskIdx >= 2)
        {
            ReturnToMenu();
            return;
        }
        if (taskIdx >= levels[levelIdx].tasks)
        {
            if (levelIdx + 1 >= levels.Length) EndGame();
            else
            {
                unlockedLevel = Mathf.Max(unlockedLevel, levelIdx + 2);
                SaveProgress();
                state = State.LevelDone;
            }
        }
        else StartTask();
    }

    void EndGame()
    {
        if (score > bestScore) bestScore = score;
        SaveProgress();
        SaveLog();
        if (taskRoot) Destroy(taskRoot);
        pieces = null;
        state = State.GameOver;
    }

    void ShowSolution()
    {
        foreach (var p in pieces) if (p.placed) Unplace(p);
        foreach (var p in pieces)
        {
            p.rot = p.solRot;
            Refresh(p);
            Place(p, p.solAnchor);
        }
    }

    // ================= UPDATE / ЖЕСТЫ =================
    void Update()
    {
        PointerInput.Poll();

        var c = cmd; cmd = Cmd.None;
        switch (c)
        {
            case Cmd.Start:
            case Cmd.Restart: StartGame(); break;
            case Cmd.Skip: if (state == State.Playing) Fail("Пропуск.", "skipped"); break;
            case Cmd.NextLevel: levelIdx++; taskIdx = 0; StartTask(); break;
        }

        if (state == State.Playing) UpdatePlaying();
        else if (state == State.Feedback)
        {
            stateTimer -= Time.deltaTime;
            if (stateTimer <= 0f) AfterFeedback();
        }
        AnimatePieces();
    }

    void UpdatePlaying()
    {
        timeLeft = currentTaskTimeLimit - (Time.time - taskStart);
        if (timeLeft <= 0f) { timeLeft = 0f; Fail("Время вышло.", "timeout"); return; }

        Vector3 wp = ScreenToWorld(PointerInput.Pos);

        // дополнительное управление поворотом: R / пробел / правая кнопка мыши.
        // на телефоне по-прежнему можно просто нажать на фигуру.
        if (PointerInput.Rotate)
        {
            Piece rotateTarget = grabbed != null ? grabbed : HitTest(wp);
            if (rotateTarget != null)
            {
                taps++;
                RotateTap(rotateTarget);
            }
        }

        if (PointerInput.Down && grabbed == null)
        {
            grabbed = HitTest(wp);
            dragging = false;
            downPx = PointerInput.Pos;
        }

        if (grabbed != null && PointerInput.Held)
        {
            // Pan: после небольшого смещения пальца начинаем перетаскивание
            if (!dragging && (PointerInput.Pos - downPx).magnitude > Screen.width * 0.025f) BeginDrag(grabbed);
            if (dragging)
            {
                grabbed.targetPos = wp + dragOffset; // сохраняем точку захвата, чтобы фигура не прыгала
                UpdateGhost(grabbed);
            }
        }

        if (PointerInput.Up && grabbed != null) EndPointer();
    }

    void BeginDrag(Piece p)
    {
        dragging = true;
        // сохраняем смещение от точки касания до центра фигуры.
        // небольшой подъём помогает видеть фигуру под пальцем на Android.
        dragOffset = p.t.position - ScreenToWorld(downPx) + Vector3.up * (cs * 0.65f);
        if (p.placed) Unplace(p);
        p.targetScale = cs;
        SetOrder(p, 50);
    }

    void EndPointer()
    {
        var p = grabbed;
        grabbed = null;

        if (!dragging)
        {
            // Tap: поворот на 90°
            taps++;
            RotateTap(p);
            return;
        }

        dragging = false;
        drags++;
        HideGhost();
        var a = CenterToAnchor(p, p.targetPos);
        if (Fits(p, a)) { Place(p, a); CheckWin(); }
        else ReturnToTray(p);
    }

    void RotateTap(Piece p)
    {
        if (!p.placed)
        {
            p.rot = (p.rot + 1) % 4;
            Refresh(p);
            return;
        }

        // фигура уже на поле: пробуем повернуть на месте, не получилось — возвращаем в лоток
        var center = new Vector2(p.anchor.x + p.w / 2f, p.anchor.y + p.h / 2f);
        Unplace(p);
        p.rot = (p.rot + 1) % 4;
        Refresh(p);
        var baseA = Vector2Int.RoundToInt(center - new Vector2(p.w / 2f, p.h / 2f));
        foreach (var j in Jiggle)
        {
            var a = baseA + j;
            if (Fits(p, a)) { Place(p, a); CheckWin(); return; }
        }
        ReturnToTray(p);
    }

    void CheckWin()
    {
        foreach (var p in pieces) if (!p.placed) return;

        // дополнительная проверка: заняты все клетки поля и нет лишних клеток.
        if (occ.Count != board.Count) return;
        foreach (var cell in board) if (!occ.ContainsKey(cell)) return;
        Win();
    }

    Piece HitTest(Vector3 wp)
    {
        for (int i = pieces.Count - 1; i >= 0; i--)
        {
            var p = pieces[i];
            float s = p.t.localScale.x;
            float half = s * 0.5f + 0.2f; // небольшой запас под палец
            foreach (var c in p.cells)
            {
                var ctr = p.t.position + new Vector3(c.x + 0.5f - p.w / 2f, c.y + 0.5f - p.h / 2f, 0f) * s;
                if (Mathf.Abs(wp.x - ctr.x) <= half && Mathf.Abs(wp.y - ctr.y) <= half) return p;
            }
        }
        return null;
    }

    void UpdateGhost(Piece p)
    {
        var a = CenterToAnchor(p, p.targetPos);
        bool ok = Fits(p, a);
        Color previewColor = ok
            ? new Color(0.15f, 0.85f, 0.30f, 0.58f)
            : new Color(0.95f, 0.15f, 0.15f, 0.48f);
        for (int i = 0; i < ghost.Count; i++)
        {
            ghost[i].gameObject.SetActive(true);
            ghost[i].transform.position = CellCenter(a + p.cells[i]);
            ghost[i].color = previewColor;
        }
    }

    void HideGhost()
    {
        if (ghost == null) return;
        foreach (var g in ghost) g.gameObject.SetActive(false);
    }

    // ================= ПОЛЕ / ФИГУРЫ =================
    bool Fits(Piece p, Vector2Int a)
    {
        foreach (var c in p.cells)
        {
            var cell = a + c;
            if (!board.Contains(cell) || occ.ContainsKey(cell)) return false;
        }
        return true;
    }

    void Place(Piece p, Vector2Int a)
    {
        p.placed = true;
        p.anchor = a;
        foreach (var c in p.cells) occ[a + c] = p;
        p.targetPos = AnchorToCenter(p, a);
        p.targetScale = cs;
        SetOrder(p, 10);
    }

    void Unplace(Piece p)
    {
        if (!p.placed) return;
        foreach (var c in p.cells) occ.Remove(p.anchor + c);
        p.placed = false;
    }

    void ReturnToTray(Piece p)
    {
        Unplace(p);
        p.targetPos = p.homePos;
        p.targetScale = p.homeScale;
        SetOrder(p, 10);
    }

    void Refresh(Piece p)
    {
        p.cells = Pentomino.Get(p.def, p.rot);
        var sz = Pentomino.Size(p.cells);
        p.w = sz.x; p.h = sz.y;
        for (int i = 0; i < 5; i++)
            p.quads[i].transform.localPosition =
                new Vector3(p.cells[i].x + 0.5f - p.w / 2f, p.cells[i].y + 0.5f - p.h / 2f, 0f);
    }

    void SetOrder(Piece p, int order)
    {
        foreach (var q in p.quads) q.sortingOrder = order;
    }

    void AnimatePieces()
    {
        if (pieces == null) return;
        float k = 1f - Mathf.Exp(-22f * Time.deltaTime);
        foreach (var p in pieces)
        {
            if (p.t == null) continue;
            p.t.position = Vector3.Lerp(p.t.position, p.targetPos, k);
            float s = Mathf.Lerp(p.t.localScale.x, p.targetScale, k);
            p.t.localScale = new Vector3(s, s, 1f);
        }
    }

    // геометрия
    Vector3 CellCenter(Vector2Int c)
    {
        return new Vector3(boardOrigin.x + (c.x + 0.5f) * cs, boardOrigin.y + (c.y + 0.5f) * cs, 0f);
    }

    Vector3 AnchorToCenter(Piece p, Vector2Int a)
    {
        return new Vector3(boardOrigin.x + (a.x + p.w / 2f) * cs, boardOrigin.y + (a.y + p.h / 2f) * cs, 0f);
    }

    Vector2Int CenterToAnchor(Piece p, Vector3 pos)
    {
        return Vector2Int.RoundToInt(new Vector2((pos.x - boardOrigin.x) / cs - p.w / 2f,
                                                 (pos.y - boardOrigin.y) / cs - p.h / 2f));
    }

    Vector3 ScreenToWorld(Vector2 sp)
    {
        return cam.ScreenToWorldPoint(new Vector3(sp.x, sp.y, -cam.transform.position.z));
    }

    SpriteRenderer Quad(Transform parent, Vector3 pos, float size, Color col, int order)
    {
        var go = new GameObject("q");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = new Vector3(size, size, 1f);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sq;
        sr.color = col;
        sr.sortingOrder = order;
        return sr;
    }

    // время
    static string F(float v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }

    static string ResultRu(string r)
    {
        return r == "solved" ? "верно" : (r == "timeout" ? "время" : "пропуск");
    }

    float AvgTime(int level)
    {
        float sum = 0; int n = 0;
        foreach (var l in log) if (l.level == level) { sum += l.time; n++; }
        return n > 0 ? sum / n : 0f;
    }

    void SaveLog()
    {
        var sb = new StringBuilder("level,task,pieces,time_sec,result,taps,drags\n");
        foreach (var l in log)
            sb.AppendLine(l.level + "," + l.task + "," + l.pieces + "," + F(l.time) + "," + l.result + "," + l.taps + "," + l.drags);
        try
        {
            var path = Path.Combine(Application.persistentDataPath, "pento_session_log.csv");
            File.WriteAllText(path, sb.ToString());
            Debug.Log("PENTO LOG saved: " + path + "\n" + sb);
        }
        catch (System.Exception e) { Debug.LogWarning("Log save failed: " + e.Message); }
    }

    // интерфейс
    GUIStyle sLabel, sBtn;

    void EnsureStyles()
    {
        if (sLabel != null) return;
        sLabel = new GUIStyle(GUI.skin.label) { wordWrap = true };
        sBtn = new GUIStyle(GUI.skin.button);
        try
        {
            var f = Font.CreateDynamicFontFromOSFont(new[] { "Roboto", "Arial", "Helvetica", "Noto Sans" }, 32);
            if (f != null) { sLabel.font = f; sBtn.font = f; }
        }
        catch { }
    }

    void Txt(Rect r, string s, float size, Color c, TextAnchor a, bool shadow = false)
    {
        sLabel.fontSize = Mathf.RoundToInt(size);
        sLabel.alignment = a;
        if (shadow)
        {
            sLabel.normal.textColor = new Color(0, 0, 0, 0.6f);
            GUI.Label(new Rect(r.x + size * 0.05f, r.y + size * 0.05f, r.width, r.height), s, sLabel);
        }
        sLabel.normal.textColor = c;
        GUI.Label(r, s, sLabel);
    }

    bool Btn(Rect r, string s, float size)
    {
        sBtn.fontSize = Mathf.RoundToInt(size);
        return GUI.Button(r, s, sBtn);
    }

    void OnGUI()
    {
        if (levels == null) return;
        EnsureStyles();

        float u = Mathf.Min(Screen.width, Screen.height) / 100f;
        float W = Screen.width, H = Screen.height;
        var cfg = levels[Mathf.Clamp(levelIdx, 0, levels.Length - 1)];
        var st = cfg.style;
        var green = new Color(.10f, .65f, .20f);
        var red = new Color(.85f, .15f, .15f);

        switch (state)
        {
            case State.Menu:
                Txt(new Rect(0, H * 0.16f, W, 12 * u), "ПЕНТАМИНО", 9 * u, st.text, TextAnchor.MiddleCenter);
                Txt(new Rect(6 * u, H * 0.16f + 13 * u, W - 12 * u, 16 * u),
                    "Перетаскивай фигуры на поле.\nТап / R / пробел — поворот на 90°.\nПенты: " + walletPents +
                    "   Рекорд: " + bestScore +
                    "\nоткрыто уровней: " + Mathf.Min(unlockedLevel, levels.Length) + "/" + levels.Length,
                    3.4f * u, st.text, TextAnchor.UpperCenter);
                if (Btn(new Rect(W / 2 - 25 * u, H * 0.48f, 50 * u, 12 * u), "ИГРАТЬ", 5.2f * u))
                    cmd = Cmd.Start;
                if (Btn(new Rect(W / 2 - 25 * u, H * 0.48f + 15 * u, 50 * u, 12 * u), "ОБУЧЕНИЕ", 5.2f * u))
                    StartTraining();
                if (Btn(new Rect(W / 2 - 25 * u, H * 0.48f + 30 * u, 50 * u, 12 * u), "ВЫХОД", 5.2f * u))
                    ExitGame();
                break;

            case State.Playing:
            case State.Feedback:
                Txt(new Rect(2 * u, 0.8f * u, W * 0.55f, 5 * u),
                    (trainingMode ? "ОБУЧЕНИЕ" : "Ур." + (levelIdx + 1) + "/" + levels.Length) +
                    "  задача " + (taskIdx + 1) + "/" + (trainingMode ? 2 : cfg.tasks),
                    3.4f * u, st.text, TextAnchor.MiddleLeft);
                Txt(new Rect(W * 0.45f, 0.8f * u, W * 0.55f - 2 * u, 5 * u),
                    "Очки: " + score + "   Пенты: " + walletPents, 3.4f * u, st.text, TextAnchor.MiddleRight);
                if (pieces != null)
                    Txt(new Rect(2 * u, 6.5f * u, W * 0.3f, 7 * u), "Фигур: " + pieces.Count,
                        3.2f * u, st.text, TextAnchor.MiddleLeft);
                Txt(new Rect(W * 0.3f, 6.2f * u, W * 0.4f, 8 * u), F(Mathf.Max(0f, timeLeft)) + " с",
                    6.5f * u, timeLeft < 8f ? red : st.text, TextAnchor.MiddleCenter);
                if (state == State.Playing &&
                    Btn(new Rect(W - 23 * u, 6.5f * u, 21 * u, 7 * u), "Сдаться", 3.4f * u))
                    ReturnToMenu();

                if (state == State.Playing && trainingMode && taskIdx < 2)
                {
                    string hint = taskIdx == 0
                        ? "Обучение: перетащи фигуру на поле"
                        : "Обучение: тап / R — поворот, затем перетащи";
                    Txt(new Rect(4 * u, H - 9 * u, W - 8 * u, 7 * u), hint, 3.4f * u, st.text, TextAnchor.MiddleCenter);
                }

                if (state == State.Feedback)
                {
                    Txt(new Rect(0, H * 0.64f, W, 11 * u), feedbackTitle, 8 * u,
                        feedbackOk ? green : red, TextAnchor.MiddleCenter, true);
                    Txt(new Rect(4 * u, H * 0.64f + 11 * u, W - 8 * u, 14 * u), feedbackSub,
                        3.8f * u, st.text, TextAnchor.UpperCenter);
                }
                break;

            case State.LevelDone:
                Txt(new Rect(0, H * 0.25f, W, 12 * u), "Уровень " + (levelIdx + 1) + " пройден!",
                    7 * u, st.text, TextAnchor.MiddleCenter);
                Txt(new Rect(4 * u, H * 0.25f + 14 * u, W - 8 * u, 20 * u),
                    "Очки: " + score + "   Всего пентов: " + walletPents + "\nСреднее время на задачу: " + F(AvgTime(levelIdx + 1)) + " с",
                    3.8f * u, st.text, TextAnchor.UpperCenter);
                if (Btn(new Rect(W / 2 - 25 * u, H * 0.55f, 50 * u, 14 * u), "ДАЛЬШЕ", 6 * u)) cmd = Cmd.NextLevel;
                break;

            case State.GameOver:
                Txt(new Rect(0, H * 0.05f, W, 12 * u), "GAME OVER", 9 * u, st.text, TextAnchor.MiddleCenter);
                var sb = new StringBuilder();
                sb.AppendLine("Очки: " + score + "   Всего пентов: " + walletPents);
                sb.AppendLine();
                foreach (var l in log)
                    sb.AppendLine("Ур." + l.level + " з" + l.task + "   фигур " + l.pieces + "   " + F(l.time) + " с   " + ResultRu(l.result));
                sb.AppendLine();
                sb.AppendLine("Среднее: ур.1 — " + F(AvgTime(1)) + " с,  ур.2 — " + F(AvgTime(2)) + " с");
                Txt(new Rect(4 * u, H * 0.05f + 13 * u, W - 8 * u, H * 0.65f), sb.ToString(),
                    3.3f * u, st.text, TextAnchor.UpperCenter);
                if (Btn(new Rect(W / 2 - 28 * u, H - 22 * u, 56 * u, 13 * u), "ИГРАТЬ СНОВА", 5 * u)) cmd = Cmd.Restart;
                break;
        }
    }
}
