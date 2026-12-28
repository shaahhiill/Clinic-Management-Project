/**
 * Month tray: a desk calendar you could put things in. Five weeks of seven
 * shallow pockets, each holding that day's record cards, under a header bar
 * with a dot for each weekday and two binding rings. The pointer picks a day:
 * its cards part and rise, and the days around it follow, the farther the
 * less. At rest the stacks lie as the month left them, with the busiest day
 * bright.
 */
import { HL } from './kernel.js';

const {
  Cam, facing, fit, prism, proj, ringAt, rings, unproj, poly, seg, spring, stepS,
  flatDot, mk, place, pointer, put, register, disposer, solid, rad,
} = HL;

const CELL = 17, W = 7 * CELL, D = 5 * CELL, HEAD = 15, PB = 5, BAR = 4;
const THICK = 1.5, REST = 0.8, OPEN = 6, LIFT = 5;

/** Cards for each day. The month starts on a Wednesday and ends on a Friday; -1 is no day at all. */
const MONTH = [
  [-1, -1, 2, 3, 2, 1, 0],
  [3, 4, 5, 3, 4, 0, 0],
  [2, 4, 5, 6, 7, 2, 0],
  [1, 3, 2, 4, 3, 1, 0],
  [2, 1, 3, 1, 0, -1, -1],
];

const falloff = (u) => (u <= 0 ? 1 : u >= 1 ? 0 : (1 - u) ** 2 * (1 + 2 * u));

/** Draws the figure into `stage`. `read` gets the words for the day under the pointer, or none. Returns what takes it away again. */
export function mountMonthTray(stage, read, value = 2.7) {
  HL.inject(document);
  const svg = HL.mk("svg", { viewBox: "0 0 400 320", "aria-hidden": "true" }, stage);
  const bag = disposer();
  const C = Cam(45, 0.5, 1.72);
  const tall = LIFT + 7 * (THICK + REST + OPEN);
  fit(C, [
    [-6, -HEAD - 3, -PB], [W + 6, -HEAD - 3, -PB], [-6, D + 6, -PB], [W + 6, D + 6, -PB],
    [W * 0.25, -HEAD / 2 - 1, BAR + 7], [4.5 * CELL, 2.5 * CELL, tall], [2.5 * CELL, 1.5 * CELL, tall * 0.75],
  ], 200, 162);
  const P = proj(C), front = facing(C);
  const g = mk("g", {}, svg);
  const R = value * CELL;
  let over = null;

  const [tray, trayIn] = rings(-6, -HEAD - 3, W + 6, D + 6, 8, 2.2);
  put(solid(g), prism(P, front, tray, trayIn, -PB, 0));

  // The header bar, its weekday dots, and the rings it hangs from.
  const [bar, barIn] = rings(-1, -HEAD, W + 1, -3, 3, 1);
  put(solid(g), prism(P, front, bar, barIn, 0, BAR));
  const middle = (-HEAD - 3) / 2;
  for (let c = 0; c < 7; c++) place(flatDot(g, C, 0.9, "dot m"), P((c + 0.5) * CELL, middle, BAR));
  for (const x of [CELL, W - CELL]) {
    const arc = (r) => Array.from({ length: 15 }, (_, i) => P(x, middle + r * Math.cos(rad(i * (180 / 14))), BAR + r * Math.sin(rad(i * (180 / 14)))));
    mk("path", { class: "sil", d: poly(arc(6.2).concat(arc(4.7).reverse())) }, g);
  }

  const days = [];
  MONTH.forEach((week, r) => week.forEach((n, c) => {
    if (n >= 0) days.push({ r, c, n, x: (c + 0.5) * CELL, y: (r + 0.5) * CELL });
  }));
  days.forEach((d, i) => { d.date = i + 1; });
  // Pockets first: they are cut into the tray, so every card lies over them.
  for (const d of days) {
    const [ring] = rings(d.x - 7.4, d.y - 7.4, d.x + 7.4, d.y + 7.4, 2.6, 0.8);
    d.pocket = mk("path", { class: "lo nf", d: poly(ringAt(P, ring, 0)) }, g);
  }
  // Then the cards, day by day from the far corner, each stack from the bottom up.
  for (const d of [...days].sort((a, b) => a.r + a.c - b.r - b.c || a.c - b.c)) {
    d.top = d.n * (THICK + REST);
    d.sp = spring(0, { eps: 0.002 });
    d.drawn = NaN;
    d.cards = Array.from({ length: d.n }, (_, k) => {
      // Nobody squares a stack of cards perfectly.
      const jx = (((k * 7 + d.date * 3) % 5) - 2) * 0.32, jy = (((k * 3 + d.date * 5) % 5) - 2) * 0.32;
      const [ring, inner] = rings(d.x - 6 + jx, d.y - 5.2 + jy, d.x + 6 + jx, d.y + 5.2 + jy, 1.4, 0.8);
      return { ring, inner, el: solid(g), jx, jy };
    });
    // The ruled line at the head of an index card, on the top one only.
    d.rule = d.n > 0 ? mk("path", { class: "lo nf" }, g) : null;
  }
  const busiest = days.reduce((a, b) => (b.n > a.n ? b : a));
  let want = busiest, lit = null;

  function drawDay(d) {
    const s = d.sp.x;
    if (s === d.drawn) return;
    d.drawn = s;
    let z = 0;
    d.cards.forEach((card, k) => {
      z = LIFT * s + k * (THICK + REST + OPEN * s);
      put(card.el, prism(P, front, card.ring, card.inner, z, z + THICK));
    });
    const last = d.cards[d.n - 1];
    if (last) {
      const y = d.y - 2.4 + last.jy;
      d.rule.setAttribute("d", seg(P(d.x - 4 + last.jx, y, z + THICK), P(d.x + 4 + last.jx, y, z + THICK)));
    }
  }
  /** An empty day has no card to light, so its pocket is lit instead. */
  const edge = (d) => (d.n > 0 ? d.cards[d.n - 1].el.sil : d.pocket);
  function light() {
    if (want === lit) return;
    if (lit) edge(lit).classList.remove("hi");
    edge(want).classList.add("hi");
    lit = want;
  }

  const B = register(stage, (dt) => {
    let moving = false;
    for (const d of days) { if (stepS(d.sp, dt)) moving = true; drawDay(d); }
    light();
    return moving;
  });
  bag.add(B.unregister);

  /** Against each stack's top as it lies at rest, so that nothing moves out from under the pointer. */
  function under([sx, sy]) {
    let best = null, near = Infinity, at = null;
    for (const d of days) {
      const [x, y] = unproj(C, sx, sy, d.top);
      const far = Math.hypot(x - d.x, y - d.y);
      if (far < near) { near = far; best = d; at = [x, y]; }
    }
    return { day: best, at };
  }

  function retarget() {
    if (over) {
      const { day, at } = over;
      for (const d of days) d.sp.t = d === day ? 1 : falloff(Math.hypot(d.x - at[0], d.y - at[1]) / R);
      want = day;
      read(`Day ${day.date}: ${day.n === 1 ? '1 card' : `${day.n} cards`}`);
    } else {
      for (const d of days) d.sp.t = 0;
      want = busiest;
      read("");
    }
    B.wake();
  }

  bag.add(pointer(stage, {
    move: (p) => { over = under(p); retarget(); },
    leave: () => { over = null; retarget(); },
  }));
  bag.add(() => svg.replaceChildren());

  return () => {
    bag.dispose();
    svg.remove();
  };
}
