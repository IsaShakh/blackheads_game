"use strict";
const $ = (id) => document.getElementById(id);
const { series, stats, logs, problems } = data;
const all = series.flatMap((s, i) => s.frames.map((f) => ({ ...f, episode: i })));
const tools = {
  Loop: "Петля",
  Tweezers: "Пинцет",
  Fingers: "Пальцы",
  VidalNeedle: "Игла",
  Spatula: "Лопатка",
};
const names = {
  forehead: "Лоб",
  nose: "Нос",
  "left-cheek": "Левая щека",
  "right-cheek": "Правая щека",
  center: "Центр",
  left: "Слева",
  right: "Справа",
  macro: "Макро",
  overview: "Обзор",
  motion: "Поток",
  portrait: "Портрет",
  grey: "Серый",
  rake: "Боковой свет",
  high: "Высокая",
  low: "Низкая",
  rest: "Покой",
  background: "Фон",
  aim: "Наведение",
  Began: "Касание",
  Moved: "Движение",
  Ended: "Отпускание",
  settled: "После переноса",
  load: "Нагрузка",
  partial: "Частичный ход",
  recovery: "Восстановление",
  InFlight: "Перенос",
  Landed: "Посадка",
  hidden: "Лоток скрыт",
  "return-Began": "Возврат лотка",
  "return-Ended": "Повторный проход",
  returned: "Крепление сохранено",
  "no-tool": "Без инструмента",
  "zone-return": "Возврат в зону",
  "detail-return": "Возврат детализации",
  Jaws: "В пинцете",
  Tray: "На лотке",
  Target: "В коже",
  AccessConfirmed: "Доступ B",
  Detached: "Отрыв",
  Completed: "Завершение",
  Collected: "Сбор",
  PartReleased: "Выход группы",
  FlightStarted: "Начало переноса",
  ...tools,
};
const title = (x) => names[x] ?? x;
const fmt = (t) => Number(t).toFixed(3);
const number = (x) => String(x).padStart(2, "0");
const labelAngle = (x) => (x == 0 ? "0° · прямо" : Math.abs(x) + "° " + (x < 0 ? "слева" : "справа"));
const unique = (xs) => [...new Set(xs)];
function el(tag, txt, cls = "") {
  const e = document.createElement(tag);
  e.className = cls;
  e.textContent = txt;
  return e;
}
function choose(id, values, selected = "", blank = false, display = title) {
  const node = $(id);
  node.replaceChildren(
    ...(blank ? [new Option("Все", "")] : []),
    ...values.map((v) => new Option(display(v), v)),
  );
  if ([...node.options].some((o) => o.value === String(selected))) node.value = selected;
  node.disabled = !blank && values.length <= 1;
}
const filters = ["tool", "kind", "zone", "side", "run", "part", "event"];
for (const id of filters) {
  const values =
    id === "event"
      ? all.flatMap((f) => f.events.map((e) => e.Event))
      : all.filter((f) => id !== "part" || f.id).map((f) => (id === "kind" ? number(f.kind) : f[id]));
  choose(id, unique(values), "", true);
}
let current = 0,
  frames = [],
  pos = 0,
  zoom = 1,
  original = false,
  dx = 0,
  dy = 0,
  inVideo = false,
  selection = null;
const video = $("film");
const frame = () => frames[pos],
  episode = () => series[current];
const hasKey = (f) => f.shots.some((s) => s.camera !== "motion");
const preferred = (f) =>
  f.shots.find(
    (s) => s.camera === "macro" && s.angle === 0 && s.light === "portrait" && s.detail === "high",
  ) || f.shots[0];
function valid(f) {
  const s = series[f.episode],
    q = $("query")
      .value.toLowerCase()
      .trim()
      .replace(/^#|^id\s*/, "");
  if (q && !(s.header.caseId || s.name).toLowerCase().includes(q) && (!f.id || String(f.id) !== q))
    return false;
  if (
    filters.some(
      (id) =>
        $(id).value &&
        (id === "event"
          ? !f.events.some((e) => e.Event === $(id).value)
          : (id === "part" && !f.id) || String(id === "kind" ? number(f.kind) : f[id]) !== $(id).value),
    )
  )
    return false;
  switch ($("status").value) {
    case "key":
      return hasKey(f);
    case "grid":
      return f.shots.some((s) => s.angle !== 0);
    case "hidden":
      return f.pieces.some((p) => p.attachment && !p.visible);
    case "reject":
      return s.checks.some((c) => c.reason && c.id === f.id && c.At === f.at);
    case "issue":
      return Boolean(f.missing || s.errors.length || s.marks.length);
    default:
      return true;
  }
}
function reset() {
  for (const id of [...filters, "query", "status"]) $(id).value = "";
}
function refresh(n = current, start = false) {
  stopVideo();
  const matches = all.filter(valid);
  if (!matches.some((f) => f.episode === n) && matches.length) n = matches[0].episode;
  current = n;
  frames = matches.filter((f) => f.episode === n);
  pos = 0;
  if (start) {
    const spot = frames.findIndex((f) => f.shots.length > 5);
    if (spot >= 0) pos = spot;
  }
  const s = episode();
  $("mobile").textContent = s.name + "  ·  Эпизоды и фильтры  ▾";
  $("episodes").replaceChildren(
    ...series.map((ep, i) => {
      const button = el("button", "", "episode" + (n === i ? " on" : ""));
      const preview = ep.frames.find((f) => f.shots.length > 5) || ep.frames.find((f) => f.shots.length);
      if (preview) {
        const img = el("img", "");
        img.src = preferred(preview).png;
        img.alt = "";
        button.append(img);
      }
      const text = el("span", "");
      text.append(
        el("b", ep.name),
        el("small", matches.filter((f) => f.episode === i).length + " / " + ep.frames.length + " поз"),
      );
      button.append(text);
      button.onclick = () => {
        if (!matches.some((f) => f.episode === i)) reset();
        refresh(i, true);
        $("left").classList.remove("open");
        $("mobile").setAttribute("aria-expanded", "false");
      };
      return button;
    }),
  );
  $("case").textContent = s.name;
  $("journal").hidden = !s.journal;
  if (s.journal) $("journal").href = s.journal;
  else $("journal").removeAttribute("href");
  $("movie").disabled = !s.video;
  $("source").textContent = "Контрольная съёмка · Run " + s.captureRun + " · " + s.fps + " к/с";
  $("found").textContent = matches.length + " из " + all.length + " моментов во всех эпизодах";
  $("scrub").max = Math.max(0, frames.length - 1);
  $("marks").replaceChildren();
  $("events").replaceChildren();
  const events = [];
  frames.forEach((f, i) => {
    const mark = el(f.events.length ? "button" : "i", "");
    mark.style.left = (100 * i) / Math.max(1, frames.length - 1) + "%";
    if (f.events.length) {
      mark.title = fmt(f.at) + " · " + f.events.map((e) => e.Event).join(" + ");
      mark.onclick = () => jump(i);
    }
    $("marks").append(mark);
    for (const event of f.events) {
      const b = el("button", "", "event");
      b.dataset.pos = i;
      const label = el("span", title(event.Event) + " · #" + event.Sequence);
      label.append(
        el("small", "ID " + event.id + " / " + event.part + " · " + event.Before + " → " + event.After),
      );
      b.append(el("time", fmt(event.At)), label);
      b.onclick = () => jump(i, event);
      $("events").append(b);
      events.push(event);
    }
  });
  $("eventsN").textContent = events.length + " из " + s.events;
  $("extent").textContent = frames.length ? fmt(frames[0].at) + " — " + fmt(frames.at(-1).at) + " с" : "";
  if (!s.video) video.removeAttribute("src");
  else if (video.getAttribute("src") !== s.video) video.src = s.video;
  selection = null;
  render();
}
function shotText(s) {
  return [title(s.camera), labelAngle(s.angle), title(s.light), title(s.detail)].join(" · ");
}
function shotOptions(s) {
  return [s.camera, s.angle, s.light, s.detail].join("/");
}
function syncOptions(selected) {
  const shots = frame().shots;
  const chosen = shots.find((s) => shotOptions(s) === selected) || preferred(frame());
  if (!chosen) return null;
  let pool = shots;
  for (const [id, key] of [
    ["scale", "camera"],
    ["angle", "angle"],
    ["light", "light"],
    ["level", "detail"],
  ]) {
    const options = unique(pool.map((s) => s[key]));
    choose(id, options, chosen[key], false, key === "angle" ? labelAngle : title);
    pool = pool.filter((s) => s[key] === chosen[key]);
  }
  const old = $("pair").value;
  const others = shots.filter((s) => s !== chosen);
  const partner =
    others.find(
      (s) =>
        s.camera === chosen.camera &&
        s.angle === 60 &&
        s.detail === chosen.detail &&
        s.light === chosen.light,
    ) ||
    others.find((s) => s.camera === chosen.camera && s.angle === 0 && s.light === chosen.light) ||
    others[0];
  choose(
    "pair",
    others.map(shotOptions),
    others.some((s) => shotOptions(s) === old) ? old : partner ? shotOptions(partner) : "",
    false,
    (k) => shotText(others.find((s) => shotOptions(s) === k)),
  );
  $("compare").options[3].disabled = !others.length;
  return chosen;
}
function changeView(id) {
  const keys = ["scale", "angle", "light", "level"];
  const end = keys.indexOf(id);
  const pool = frame().shots.filter((s) =>
    [s.camera, s.angle, s.light, s.detail].slice(0, end + 1).every((v, i) => String(v) === $(keys[i]).value),
  );
  const match =
    pool.find((s) => s.light === $("light").value && s.detail === $("level").value) ||
    pool.find((s) => s.light === "portrait") ||
    pool[0];
  selection = shotOptions(match);
  render();
}
function fit() {
  for (const key of ["a", "b"]) {
    const node = $(key),
      img = node.querySelector("img"),
      box = img.parentNode;
    if (node.hidden || !img.naturalWidth) continue;
    const scale = original
      ? 1
      : Math.min(box.clientWidth / img.naturalWidth, box.clientHeight / img.naturalHeight);
    img.style.width = img.naturalWidth * scale * zoom + "px";
    img.style.transform = "translate(-50%,-50%) translate(" + dx + "px," + dy + "px)";
  }
}
function pane(id, s, f) {
  $(id).hidden = !s;
  if (!s) return;
  const img = $(id).querySelector("img");
  img.onload = fit;
  if (img.getAttribute("src") !== s.png) img.src = s.png;
  $(id).querySelector(".caption").textContent =
    fmt(f.at) +
    " с · " +
    Number(s.spanMm.toFixed(1)).toLocaleString("ru") +
    " мм · " +
    s.angle +
    "° · " +
    title(s.light) +
    " · " +
    title(s.detail);
}
function images() {
  const f = frame(),
    s = syncOptions(selection);
  $("original").hidden = !s;
  $("info").hidden = !!s;
  $("info").textContent = "У этой записи нет изображения";
  $("pair").hidden = $("compare").value !== "pair";
  if (!s) {
    $("angles").hidden = true;
    $("pair").hidden = true;
    pane("a");
    pane("b");
    $("scale").disabled = $("angle").disabled = $("light").disabled = $("level").disabled = true;
    return;
  }
  $("original").href = s.png;
  const grid = frames
    .map((v, i) => ({ i, v }))
    .filter((o) => o.v.shots.some((s) => s.angle !== 0) && o.v.tool === f.tool)
    .sort((a, b) => Math.abs(a.v.at - f.at) - Math.abs(b.v.at - f.at))[0];
  $("angles").hidden = !grid || grid.i === pos;
  if (grid) {
    $("angles").textContent = "К ракурсам · " + fmt(grid.v.at) + " с";
    $("angles").onclick = () => {
      selection = null;
      jump(grid.i);
    };
  }
  pane("a", s, f);
  const mode = $("compare").value;
  let other,
    second = f;
  if (mode === "pair") other = f.shots.find((v) => shotOptions(v) === $("pair").value);
  if (mode === "prev" || mode === "next") {
    second = frames[pos + (mode === "prev" ? -1 : 1)];
    if (second) other = second.shots.find((v) => shotOptions(v) === shotOptions(s)) || preferred(second);
  }
  pane("b", other, second);
  fit();
}
function counter(title, value) {
  const node = el("div", "", "counter");
  node.append(el("small", title), el("strong", value));
  return node;
}
function facts(f) {
  const p = f.pieces.find((v) => v.id === f.id && v.part === f.part);
  $("counters").replaceChildren(
    counter("Очки", f.score),
    counter("Осталось", f.remaining),
    counter("Собрано", f.collected),
  );
  const list = [
    ["Инструмент", title(f.tool)],
    ["Зона", title(f.zone)],
    ["Сторона", title(f.side)],
    ["Вид", number(f.kind)],
    ["ID / часть", f.id ? f.id + " / " + f.part : "Фон"],
    ["Состояние", title(f.stage)],
    ["Владелец", p ? title(p.owner) : "—"],
    ["Связь", p ? (p.linked ? "Есть" : "Нет") : "—"],
    ["Доступ B", p && [2, 3].includes(p.kind) ? (p.accessB ? "Открыт" : "Закрыт") : "—"],
    ["Отображение", p ? (p.visible ? "Меш" : p.representation === "dome" ? "Купол" : "Скрыто") : "Фон"],
    ["Посадки", f.landings],
    ["Поза", f.poseIndex || "—"],
  ];
  $("facts").replaceChildren(...list.flatMap(([k, v]) => [el("dt", k), el("dd", String(v))]));
  $("parts").replaceChildren();
  const mount = f.events.find((e) => e.mount)?.mount;
  if (mount)
    $("parts").append(
      el(
        "p",
        "Лоток " +
          mount.CarrierId +
          " · слот " +
          mount.Slot +
          " · " +
          mount.LocalM.map((n) => Number((n * 1000).toFixed(4))).join(", ") +
          " мм",
      ),
    );
  if (p?.attachment) $("parts").append(el("p", p.attachment, "mono"));
  if (p?.attachment && !p.visible) {
    const next = episode().frames.find(
      (v) =>
        v.sample > f.sample &&
        v.run === f.run &&
        v.pieces.some(
          (w) => w.id === f.id && w.part === f.part && w.visible && w.attachment === p.attachment,
        ),
    );
    if (next) {
      const btn = el("button", "К возврату · " + fmt(next.at) + " с");
      btn.onclick = () => {
        if (!frames.some((v) => v.sample === next.sample)) {
          reset();
          refresh();
        }
        jump(frames.findIndex((v) => v.sample === next.sample));
      };
      $("parts").append(btn);
    }
  }
  for (const other of f.pieces.filter((q) => q !== p)) {
    $("parts").append(
      el(
        "p",
        "ID " +
          other.id +
          " / " +
          other.part +
          " · " +
          title(other.owner) +
          " · " +
          (other.linked ? "связана" : "свободна"),
      ),
    );
  }
  $("linkage").replaceChildren();
  for (const decision of episode().checks.filter(
    (c) => c.id === f.id && c.part === f.part && c.reason && c.At === f.at,
  )) {
    $("linkage").append(el("p", "Отказ · " + decision.reason + " · " + decision.At + " с"));
  }
  if (episode().errors.length) $("linkage").append(el("p", "Есть расхождения. Откройте проверку."));
  for (const event of f.events) {
    $("linkage").append(
      el("p", "#" + event.Sequence + " " + event.Event + " · " + event.At + " с"),
      el(
        "small",
        event.missing ||
          "Очки " +
            event.Score +
            " · собрано " +
            event.CollectedCount +
            " · Δ " +
            ((f.at - event.At) * 1000).toFixed(3) +
            " мс",
      ),
    );
  }
  for (const b of $("events").children) b.classList.toggle("on", +b.dataset.pos === pos);
}
function render() {
  const f = frame();
  $("info").hidden = !!f;
  for (const id of ["photoTools", "tools", "timeline", "right"]) $(id).hidden = !f;
  if (!f) {
    $("angles").hidden = true;
    pane("a");
    pane("b");
    $("info").textContent =
      $("status").value === "reject"
        ? "Нет отказов в снятых позах. Отказы из журналов и результаты тестов меню доступны в разделе «Проверка»."
        : "Нет совпадений. Сбросьте фильтры.";
    return;
  }
  $("time").textContent = fmt(f.at) + " с";
  $("number").textContent = pos + 1 + " / " + frames.length;
  $("stageName").textContent =
    title(f.tool) + " · " + title(f.stage) + " · " + (f.movie < 0 ? "контрольная поза" : "кадр " + f.movie);
  $("scrub").value = pos;
  $("prev").disabled = !pos;
  $("next").disabled = pos >= frames.length - 1;
  $("seek").value = fmt(f.at);
  if (inVideo) $("angles").hidden = true;
  facts(f);
  if (!inVideo) images();
}
// Pin the event's PNG when seeking an off-grid transition in the film. Manual
// scrubbing releases the pin, and reports the frame actually decoded at that time.
let pinned = null;
video.onseeking = () => {
  if (pinned !== null && Math.abs(video.currentTime - pinned) > 1e-6) pinned = null;
};
function jump(i, event) {
  if (!frames.length) return;
  pos = Math.min(frames.length - 1, Math.max(0, i));
  if (inVideo) {
    video.pause();
    pinned = event?.At ?? frame().at;
    video.currentTime = pinned;
  }
  render();
}
function closest(time, keys = false) {
  return frames.reduce((best, f, i) => {
    if (keys && !hasKey(f)) return best;
    return best < 0 || Math.abs(f.at - time) < Math.abs(frames[best].at - time) ? i : best;
  }, -1);
}
function stopVideo() {
  video.pause();
  inVideo = false;
  video.hidden = true;
  $("videoTools").hidden = true;
  $("photoTools").hidden = false;
  $("still").classList.add("on");
  $("movie").classList.remove("on");
  for (const key of ["scale", "angle", "level", "light"]) $(key).hidden = false;
}
function startVideo() {
  if (!frame() || inVideo || !episode().video) return;
  inVideo = true;
  $("angles").hidden = true;
  pane("a");
  pane("b");
  $("info").hidden = true;
  $("videoTools").hidden = false;
  $("photoTools").hidden = true;
  $("movie").classList.add("on");
  $("still").classList.remove("on");
  for (const key of ["scale", "angle", "level", "light"]) $(key).hidden = true;
  video.hidden = false;
  video.playbackRate = +$("rate").value;
  pinned = frame().at;
  video.currentTime = pinned;
}
function play() {
  startVideo();
  if (!inVideo) return;
  if (video.paused)
    video.play().catch((e) => {
      $("delta").textContent = e.message;
    });
  else video.pause();
}
video.onpause = () => ($("play").textContent = "Пуск");
video.onplay = () => {
  pinned = null;
  $("play").textContent = "Пауза";
};
video.ontimeupdate = () => {
  if (!inVideo) return;
  const time = video.currentTime;
  const n = closest(time, true);
  $("nearest").disabled = n < 0;
  $("delta").textContent =
    n < 0 ? "Нет контрольного PNG" : "Δ " + ((frames[n].at - time) * 1000).toFixed(2) + " мс";
  if (!video.paused || pinned === null) {
    const movie = Math.floor(time * episode().fps + 1e-7);
    const idx = frames.findIndex((f) => f.movie === movie);
    if (idx >= 0 && idx !== pos) {
      pos = idx;
      render();
    }
  }
  const offset = Math.abs(frame().at - time);
  $("time").textContent = fmt(time) + " с";
  if (offset > 1 / episode().fps || (video.paused && offset > 0.00001))
    $("delta").textContent += " · поза " + fmt(frame().at) + " с";
};
video.onseeked = video.ontimeupdate;
$("nearest").onclick = () => {
  const n = closest(video.currentTime, true);
  if (n < 0) return;
  const delta = (frames[n].at - video.currentTime) * 1000;
  stopVideo();
  selection = null;
  jump(n);
  $("stageName").textContent += " · от видео " + delta.toFixed(2) + " мс";
};
$("rate").onchange = () => (video.playbackRate = +$("rate").value);
$("movie").onclick = startVideo;
$("play").onclick = play;
$("still").onclick = () => {
  stopVideo();
  render();
};
$("prev").onclick = () => jump(pos - 1);
$("next").onclick = () => jump(pos + 1);
$("scrub").oninput = (e) => jump(+e.target.value);
$("go").onclick = () => jump(closest(+$("seek").value));
$("seek").onkeydown = (e) => {
  if (e.key === "Enter") $("go").click();
};
$("reset").onclick = () => {
  reset();
  refresh(current, true);
};
$("mobile").onclick = () => $("mobile").setAttribute("aria-expanded", $("left").classList.toggle("open"));
for (const id of [...filters, "status"]) $(id).onchange = () => refresh();
$("query").oninput = () => refresh();
for (const id of ["scale", "angle", "light", "level"]) $(id).onchange = () => changeView(id);
$("compare").onchange = images;
$("pair").onchange = images;
$("fit").onclick = () => {
  zoom = 1;
  original = false;
  dx = dy = 0;
  fit();
};
$("one").onclick = () => {
  zoom = 1;
  original = true;
  dx = dy = 0;
  fit();
};
$("plus").onclick = () => {
  zoom = Math.min(10, zoom * 1.4);
  fit();
};
$("minus").onclick = () => {
  zoom = Math.max(0.5, zoom / 1.4);
  fit();
};
$("full").onclick = async () => {
  if (document.fullscreenElement) await document.exitFullscreen();
  else await $("work").requestFullscreen();
};
new ResizeObserver(fit).observe($("stage"));
for (const node of document.querySelectorAll(".photo")) {
  node.onpointerdown = (e) => {
    node.setPointerCapture(e.pointerId);
  };
  node.onpointermove = (e) => {
    if (node.hasPointerCapture(e.pointerId)) {
      dx += e.movementX;
      dy += e.movementY;
      fit();
    }
  };
  node.ondblclick = () => $("fit").click();
  node.onwheel = (e) => {
    e.preventDefault();
    $(e.deltaY > 0 ? "minus" : "plus").click();
  };
}
document.addEventListener("keydown", (e) => {
  if ($("qa").open || /INPUT|SELECT|VIDEO/.test(e.target.tagName) || !frame()) return;
  if (e.ctrlKey || e.altKey || e.metaKey) return;
  if (e.key === " " && e.target.tagName !== "BUTTON") {
    e.preventDefault();
    play();
    return;
  }
  const action = { ArrowRight: "next", ArrowLeft: "prev", "+": "plus", "-": "minus", f: "full", F: "full" }[
    e.key
  ];
  if (action) {
    e.preventDefault();
    $(action).click();
  }
});
$("quality").onclick = () => {
  $("qa").showModal();
  $("qa").scrollTop = 0;
};
$("close").onclick = () => $("qa").close();
$("sha").textContent = data.sha.slice(0, 9);
for (const [k, v] of Object.entries({
  episodes: "Эпизоды",
  png: "PNG",
  videos: "Видео",
  events: "Переходы",
  linked: "Связано",
  missing: "Пропуски",
  duplicates: "Дубликаты",
  versions: "Версии не совпали",
  reconstructed: "Реконструкции",
  unverified: "Только журнал",
  rows: "Строки CSV",
}))
  $("metrics").append(counter(v, stats[k]));
$("problems").textContent = problems.join(" · ");
if (data.v1.length) {
  const block = el("div", "", "section"),
    table = el("table", ""),
    head = el("tr", "");
  block.id = "v1";
  const link = (url, label) => {
    const a = el("a", label + " ↗");
    a.href = url;
    a.target = "_blank";
    a.rel = "noopener";
    return a;
  };
  const labels = { same: "Совпали входы и время", different: "Есть различия", error: "Ошибка сверки" };
  const result = data.v1Status.error ? "error" : data.v1Status.different ? "different" : "same";
  $("external").hidden = false;
  $("external").textContent = "V1 · " + labels[result] + " →";
  $("external").onclick = () => {
    $("quality").click();
    block.scrollIntoView();
  };
  block.append(
    el("h2", "Независимые прогоны V1 · " + data.v1.length),
    el(
      "p",
      "Счётчик «Связано» относится к журналам самой сцены Nose. Здесь сравниваются входы, порядок и время переходов с отдельным стендом. Его записи не привязаны к PNG.",
    ),
    link("validation/v1.csv", "Сравнение в CSV"),
    document.createTextNode(" · "),
    link("validation/v1.json", "Все времена"),
  );
  for (const h of ["Журнал", "Run V1", "Отличия во входах", "Макс. |Δ|, мс", "Проверка"])
    head.append(el("th", h));
  table.append(head);
  for (const r of data.v1) {
    const tr = el("tr", ""),
      cell = el("td", "");
    cell.append(link(r.file, r.layout + " · " + r.fps + " " + r.mode));
    tr.append(cell);
    for (const text of [
      r.officialRun,
      Object.keys(r.differentInputs).join(", ") || "—",
      r.maxAbsNs == null ? "—" : (r.maxAbsNs / 1e6).toFixed(6).replace(".", ","),
    ])
      tr.append(el("td", text));
    tr.append(el("td", r.errors.join(" · ") || labels[r.status], r.status === "same" ? "" : "accent"));
    table.append(tr);
  }
  const scroll = el("div", "", "scroll");
  scroll.append(table);
  block.append(scroll);
  $("logs").append(block);
}
if (data.menu.length) {
  const block = el("div", "", "section"),
    link = el("a", "Проверка меню в Unity ↗");
  link.href = "tests/capture.xml";
  link.target = "_blank";
  link.rel = "noopener";
  block.append(link, el("p", "Отказ при применении раскладки проверен отдельно от игровых действий."));
  for (const entry of data.menu) block.append(el("p", entry, "muted"));
  $("logs").append(block);
}
for (const s of series) {
  for (const r of [...s.orphaned, ...s.marks]) {
    const key = r.Sequence != null ? " #" + r.Sequence : "";
    $("logs").append(
      el(
        "p",
        s.name +
          " · Run " +
          r.run +
          " · " +
          (r.Event || r.type) +
          key +
          " · " +
          r.At +
          " с · Нет подтверждённого снимка",
        "accent",
      ),
    );
  }
}
for (const log of logs) {
  const block = el("div", "", "section"),
    link = el("a", log.name + " ↗");
  link.href = log.file;
  link.target = "_blank";
  link.rel = "noopener";
  block.append(
    link,
    el(
      "p",
      log.synthetic
        ? "R5a · синтетический пример другой версии. Без изображений."
        : "Внешний журнал. Нет карты кадров.",
      "accent",
    ),
  );
  block.append(
    el(
      "p",
      Object.entries(log.types)
        .map(([k, v]) => k + " × " + v)
        .join(" · "),
      "muted",
    ),
  );
  const table = el("table", ""),
    head = el("tr", "");
  for (const h of ["Run", "Кадр", "Время", "ID / часть", "Событие", "После"]) head.append(el("th", h));
  table.append(head);
  for (const r of log.events) {
    const tr = el("tr", "");
    for (const t of [
      r.run,
      r.frame,
      r.At,
      r.id != null ? r.id + " / " + r.part : "—",
      r.Event ? r.Event + " #" + r.Sequence : r.reason ? r.type + " · " + r.reason : r.type,
      r.After ?? "—",
    ])
      tr.append(el("td", t));
    table.append(tr);
  }
  const scroll = el("div", "", "scroll");
  scroll.append(table);
  block.append(scroll);
  $("logs").append(block);
}
for (const table of $("logs").querySelectorAll("table")) {
  const [header, ...rows] = table.rows;
  for (const row of rows)
    [...row.cells].forEach((cell, i) => (cell.dataset.heading = header.cells[i].textContent));
}
refresh(0, true);
