/**
 * Calculations for an activity calendar: the period, the week layout, the colour levels, the
 * summary statistics and the isometric columns. Everything here is a pure function of plain
 * dates and counts, so the idioms that draw a calendar can be tested with a fixed array.
 *
 * A date is a calendar day written YYYY-MM-DD. It has no time and no zone: the server has
 * already divided the days in the reader's time zone. Arithmetic goes through the day number
 * (days since 1970-01-01), so a daylight saving change never moves a day.
 */

export interface ActivityDay {
  date: string;
  count: number;
}

export type ActivityLevel = 0 | 1 | 2 | 3 | 4;

export interface ActivityRange {
  from: string;
  to: string;
}

export interface ActivityPeriodOption {
  value: string;
  label: string;
}

/** The default period: the 365 days that end today. */
export const LAST_12_MONTHS = 'last-12-months';

const DAY_MS = 86_400_000;
const DATE = /^(\d{4})-(\d{2})-(\d{2})$/;

/** Days since 1970-01-01. Throws for text that is not a real calendar day. */
export function dayNumber(date: string): number {
  const parts = DATE.exec(date);
  if (parts) {
    const [year, month, day] = [Number(parts[1]), Number(parts[2]), Number(parts[3])];
    const time = Date.UTC(year, month - 1, day);
    const check = new Date(time);
    if (
      check.getUTCFullYear() === year &&
      check.getUTCMonth() === month - 1 &&
      check.getUTCDate() === day
    )
      return time / DAY_MS;
  }
  throw new RangeError(`Not a calendar day: ${date}`);
}

export function dateOf(day: number): string {
  return new Date(day * DAY_MS).toISOString().slice(0, 10);
}

export function isActivityDate(text: string | null | undefined): text is string {
  if (!text) return false;
  try {
    dayNumber(text);
    return true;
  } catch {
    return false;
  }
}

/** 0 is Sunday. 1970-01-01 was a Thursday. */
export function weekdayOf(day: number): number {
  return (((day + 4) % 7) + 7) % 7;
}

/** The calendar day it is now in a time zone. */
export function todayIn(timeZone: string, now: Date = new Date()): string {
  const parts = new Intl.DateTimeFormat('en-US', {
    timeZone,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).formatToParts(now);
  const part = (type: string) => parts.find((p) => p.type === type)?.value ?? '';
  return `${part('year')}-${part('month')}-${part('day')}`;
}

/** The IANA name of the browser's time zone. */
export function browserTimeZone(): string {
  return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
}

/**
 * The choices of the period select box: the last 12 months, then the years from this year
 * back to the start year. A start year after this year is read as this year.
 */
export function periodOptions(today: string, startYear: number): ActivityPeriodOption[] {
  const thisYear = Number(today.slice(0, 4));
  const first = Number.isInteger(startYear) ? Math.min(startYear, thisYear) : thisYear;
  const options: ActivityPeriodOption[] = [{ value: LAST_12_MONTHS, label: 'Last 12 months' }];
  for (let year = thisYear; year >= first; year--)
    options.push({ value: String(year), label: String(year) });
  return options;
}

/** A remembered period that is no longer one of the choices becomes the default. */
export function resolvePeriod(period: string | undefined, options: ActivityPeriodOption[]): string {
  return period && options.some((option) => option.value === period) ? period : LAST_12_MONTHS;
}

/** A year no later than this year, or the default. Used before the choices are known. */
export function plausiblePeriod(period: string | undefined, today: string): string {
  return period && /^\d{4}$/.test(period) && Number(period) >= 1970 && period <= today.slice(0, 4)
    ? period
    : LAST_12_MONTHS;
}

/** The first and last day of a period. A year is January 1 to December 31. */
export function periodRange(period: string, today: string): ActivityRange {
  if (/^\d{4}$/.test(period)) return { from: `${period}-01-01`, to: `${period}-12-31` };
  return { from: dateOf(dayNumber(today) - 364), to: today };
}

/**
 * The boundaries of the four levels: the quartiles of the counts of the days that have items.
 * A count at or below the first boundary is level 1, above the third is level 4.
 */
export function levelThresholds(counts: number[]): [number, number, number] {
  const active = counts.filter((count) => count > 0).sort((a, b) => a - b);
  if (!active.length) return [0, 0, 0];
  const quartile = (k: number) => active[Math.ceil((k * active.length) / 4) - 1]!;
  return [quartile(1), quartile(2), quartile(3)];
}

export function levelOf(count: number, thresholds: readonly number[]): ActivityLevel {
  if (count <= 0) return 0;
  if (count <= thresholds[0]!) return 1;
  if (count <= thresholds[1]!) return 2;
  if (count <= thresholds[2]!) return 3;
  return 4;
}

/**
 * The counts each level stands for, as the legend words them: "1–2", "3", "7+". A level no
 * day can reach (two boundaries are equal, or nothing is above the third) has no text.
 */
export function levelLabels(thresholds: readonly number[], max: number): (string | null)[] {
  const [a, b, c] = thresholds as [number, number, number];
  const span = (low: number, high: number) =>
    high < low ? null : low === high ? String(low) : `${low}–${high}`;
  if (max <= 0) return [null, null, null, null];
  return [span(1, a), span(a + 1, b), span(b + 1, c), max > c ? `${c + 1}+` : null];
}

export interface CalendarCell {
  date: string;
  count: number;
  level: ActivityLevel;
  /** Column: the week of the period, from 0. */
  week: number;
  /** Row: 0 is Sunday. */
  weekday: number;
  /** After today. Drawn as a blank, with no link and no focus. */
  future: boolean;
}

export interface CalendarLayout {
  from: string;
  to: string;
  cells: CalendarCell[];
  /** Columns. At most 54: a leap year that starts on a Saturday. */
  weeks: number;
  /** The column where each month name goes. */
  months: { week: number; label: string }[];
  max: number;
  thresholds: [number, number, number];
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
export const WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

function countsByDay(days: readonly ActivityDay[]): Map<number, number> {
  const counts = new Map<number, number>();
  for (const day of days) {
    if (!isActivityDate(day.date) || !(day.count > 0)) continue;
    const key = dayNumber(day.date);
    counts.set(key, (counts.get(key) ?? 0) + Math.floor(day.count));
  }
  return counts;
}

/** One column for each week and one row for each weekday, for every day of the period. */
export function layoutCalendar(
  from: string,
  to: string,
  days: readonly ActivityDay[],
  today: string
): CalendarLayout {
  const first = dayNumber(from);
  const last = Math.max(first, dayNumber(to));
  const now = dayNumber(today);
  const counts = countsByDay(days);
  const offset = weekdayOf(first);
  const shown: number[] = [];
  for (let day = first; day <= last && day <= now; day++) shown.push(counts.get(day) ?? 0);
  const thresholds = levelThresholds(shown);
  const cells: CalendarCell[] = [];
  const months: { week: number; label: string }[] = [];
  for (let day = first; day <= last; day++) {
    const future = day > now;
    const count = future ? 0 : (counts.get(day) ?? 0);
    const week = Math.floor((day - first + offset) / 7);
    const date = dateOf(day);
    cells.push({
      date,
      count,
      level: levelOf(count, thresholds),
      week,
      weekday: weekdayOf(day),
      future,
    });
    if (day === first || date.endsWith('-01')) {
      const label = MONTHS[Number(date.slice(5, 7)) - 1]!;
      // A month that leaves no room for its name before the next one gives way to it.
      if (months.length && week - months[months.length - 1]!.week < 3) months.pop();
      months.push({ week, label });
    }
  }
  return {
    from,
    to: dateOf(last),
    cells,
    weeks: Math.floor((last - first + offset) / 7) + 1,
    months,
    max: shown.reduce((a, b) => Math.max(a, b), 0),
    thresholds,
  };
}

export interface ActivityStreak {
  days: number;
  from: string;
  to: string;
}

export interface ActivityStats {
  /** The sum of the daily counts. An item that counts on two days is counted twice. */
  total: number;
  from: string;
  /** The last day counted: today for a period that contains today. */
  to: string;
  /** Missing when every day is empty. The most recent day wins a tie. */
  busiest: ActivityDay | null;
  /** Missing when every day is empty. The most recent streak wins a tie. */
  longest: ActivityStreak | null;
  /**
   * The streak that ends today or yesterday; zero days when both are empty. Missing for a
   * period that does not contain today.
   */
  current: { days: number; from: string | null; to: string | null } | null;
}

/** The four summary statistics, all inside the period. A streak is cut at the period's ends. */
export function summarize(
  from: string,
  to: string,
  days: readonly ActivityDay[],
  today: string
): ActivityStats {
  const first = dayNumber(from);
  const now = dayNumber(today);
  const end = Math.max(first, dayNumber(to));
  const last = Math.max(first, Math.min(end, now));
  const counts = countsByDay(days);
  const at = (day: number) =>
    day >= first && day <= last && day <= now ? (counts.get(day) ?? 0) : 0;

  let total = 0;
  let busiest: ActivityDay | null = null;
  let longest: ActivityStreak | null = null;
  let run = 0;
  for (let day = first; day <= last; day++) {
    const count = at(day);
    total += count;
    if (count > 0 && count >= (busiest?.count ?? 0)) busiest = { date: dateOf(day), count };
    run = count > 0 ? run + 1 : 0;
    if (run > 0 && run >= (longest?.days ?? 0))
      longest = { days: run, from: dateOf(day - run + 1), to: dateOf(day) };
  }

  let current: ActivityStats['current'] = null;
  if (now >= first && now <= end) {
    // Today without items yet does not break a streak that reached yesterday.
    let tail = at(now) > 0 ? now : now - 1;
    if (at(tail) > 0) {
      const streakEnd = tail;
      while (at(tail - 1) > 0) tail--;
      current = { days: streakEnd - tail + 1, from: dateOf(tail), to: dateOf(streakEnd) };
    } else current = { days: 0, from: null, to: null };
  }
  return { total, from, to: dateOf(last), busiest, longest, current };
}

/** "Dec 12, 2026". The year can be left out where the period already shows it. */
export function formatActivityDate(date: string, withYear = true): string {
  const [, year, month, day] = DATE.exec(date) ?? [];
  if (!year) return date;
  return `${MONTHS[Number(month) - 1]} ${Number(day)}${withYear ? `, ${year}` : ''}`;
}

/** "Mar 3 – Mar 14, 2026", or with both years when the range crosses a new year. */
export function formatActivityRange(from: string, to: string): string {
  if (from === to) return formatActivityDate(from);
  const sameYear = from.slice(0, 4) === to.slice(0, 4);
  return `${formatActivityDate(from, !sameYear)} – ${formatActivityDate(to)}`;
}

export function itemCount(count: number): string {
  return count === 1 ? '1 item' : `${count.toLocaleString('en-US')} items`;
}

export function dayCount(days: number): string {
  return days === 1 ? '1 day' : `${days.toLocaleString('en-US')} days`;
}

/** The accessible name of a day: the date as it is linked, then the number. */
export function cellName(cell: Pick<CalendarCell, 'date' | 'count'>): string {
  return `${cell.date}, ${itemCount(cell.count)}`;
}

/** What the pointer reads on a day, in the grid and on a column: the number, then the date in words. */
export function dayTip(cell: Pick<CalendarCell, 'date' | 'count'>): string {
  return `${cell.count ? itemCount(cell.count) : 'No items'} on ${formatActivityDate(cell.date)}`;
}

/** One sentence with the numbers the summary cards show, for a drawing that cannot be read cell by cell. */
export function describeStats(stats: ActivityStats): string {
  const parts = [`${itemCount(stats.total)} from ${formatActivityRange(stats.from, stats.to)}`];
  if (stats.busiest)
    parts.push(
      `busiest day ${formatActivityDate(stats.busiest.date)} with ${itemCount(stats.busiest.count)}`
    );
  if (stats.longest) parts.push(`longest streak ${dayCount(stats.longest.days)}`);
  if (stats.current) parts.push(`current streak ${dayCount(stats.current.days)}`);
  return parts.join('; ') + '.';
}

/**
 * Where the picture is seen from. Turn goes to the next one and changes one thing: the weekday
 * in front, or the week that is nearest. Time runs from left to right in all four.
 *
 *   0  Sunday in front, the first week nearest: the weeks rise to the right. The default.
 *   1  Sunday in front, the last week nearest: the weeks fall to the right.
 *   2  Saturday in front, the last week nearest.
 *   3  Saturday in front, the first week nearest.
 *
 * A day that a column hides in one view stands in front of that column two turns away.
 * Mirroring the picture would not do that: what is behind stays behind.
 */
export type IsometricTurn = 0 | 1 | 2 | 3;

export function nextTurn(turn: IsometricTurn): IsometricTurn {
  return ((turn + 1) % 4) as IsometricTurn;
}

/** A remembered view, or the default when it is not one of the four. */
export function plausibleTurn(value: unknown): IsometricTurn {
  return value === 1 || value === 2 || value === 3 ? value : 0;
}

export interface IsometricOptions {
  /** Width of one tile on screen. The tile is half as tall as it is wide. */
  tile?: number;
  /** Height of the column of the busiest day. */
  maxHeight?: number;
  /** Height of the letters of a month or weekday name. */
  nameSize?: number;
  /** Where the picture is seen from. */
  turn?: IsometricTurn;
}

/** A month or weekday name beside the columns. */
export interface IsometricName {
  text: string;
  /** Where the name starts or ends. It runs away from the columns. */
  x: number;
  /** The baseline. */
  y: number;
  anchor: 'start' | 'end';
}

export interface IsometricColumn {
  date: string;
  count: number;
  level: ActivityLevel;
  /** Screen height of the column. Zero for a day without items: only the floor tile is drawn. */
  height: number;
  /** Polygon points of the top face, and of the two visible sides when the column has height. */
  top: string;
  left: string | null;
  right: string | null;
}

export interface IsometricScene {
  turn: IsometricTurn;
  /** The block of columns, from 0,0. Some of it stays empty: the room of the tallest column. */
  width: number;
  height: number;
  /** Back to front: drawing them in this order lets a nearer column cover a farther one. */
  columns: IsometricColumn[];
  /** Below the front edge that runs along the weeks, each at the week where its month starts. */
  months: IsometricName[];
  /** Beside the other front edge, each next to its row. The rows the grid names. */
  weekdays: IsometricName[];
  nameSize: number;
  /**
   * The frame of the drawing: x, y, width, height. It holds what is drawn from all four sides
   * and no more, with a letter height above and below, so a turn changes the picture and
   * moves nothing around it. The whole block when no day is drawn.
   */
  view: [number, number, number, number];
}

/** Room kept for a name of three letters, in letter heights. */
const NAME_REACH = 2.4;
const TURNS: readonly IsometricTurn[] = [0, 1, 2, 3];

interface IsometricSizes {
  halfWidth: number;
  halfHeight: number;
  maxHeight: number;
  nameSize: number;
}

/** What one side shows, and the room it takes: left, top, right, bottom. No room without a day. */
interface IsometricSide {
  columns: IsometricColumn[];
  months: IsometricName[];
  weekdays: IsometricName[];
  room: [number, number, number, number] | null;
}

function isometricSide(
  layout: CalendarLayout,
  turn: IsometricTurn,
  { halfWidth, halfHeight, maxHeight, nameSize }: IsometricSizes
): IsometricSide {
  const sundayInFront = turn < 2;
  const rising = turn === 0 || turn === 3;
  /** The row of a weekday, counted from the back. */
  const rowOf = (weekday: number) => (sundayInFront ? 6 - weekday : weekday);
  /** The back corner of the floor tile of a week and a row. */
  const place = (week: number, row: number): [number, number] =>
    rising
      ? [(week + row + 1) * halfWidth, maxHeight + (layout.weeks - 1 - week + row) * halfHeight]
      : [(7 + week - row) * halfWidth, maxHeight + (week + row) * halfHeight];
  const point = (x: number, y: number) => `${round(x)},${round(y)}`;
  const drawn: { depth: number; column: IsometricColumn }[] = [];
  let firstWeek = -1;
  let lastWeek = -1;
  let top = Infinity;
  let bottom = -Infinity;
  for (const cell of layout.cells) {
    if (cell.future) continue;
    if (firstWeek < 0) firstWeek = cell.week;
    lastWeek = cell.week;
    const height =
      cell.count > 0 && layout.max > 0 ? Math.sqrt(cell.count / layout.max) * maxHeight : 0;
    const [x, y] = place(cell.week, rowOf(cell.weekday));
    top = Math.min(top, y - height);
    bottom = Math.max(bottom, y + 2 * halfHeight);
    const [back, right, front, left] = [
      [x, y - height],
      [x + halfWidth, y + halfHeight - height],
      [x, y + 2 * halfHeight - height],
      [x - halfWidth, y + halfHeight - height],
    ] as const;
    drawn.push({
      depth: y,
      column: {
        date: cell.date,
        count: cell.count,
        level: cell.level,
        height: round(height),
        top: [back, right, front, left].map(([px, py]) => point(px, py)).join(' '),
        left: height
          ? [left, front, [front[0], front[1] + height], [left[0], left[1] + height]]
              .map(([px, py]) => point(px!, py!))
              .join(' ')
          : null,
        right: height
          ? [front, right, [right[0], right[1] + height], [front[0], front[1] + height]]
              .map(([px, py]) => point(px!, py!))
              .join(' ')
          : null,
      },
    });
  }
  if (lastWeek < 0) return { columns: [], months: [], weekdays: [], room: null };
  // Two columns cover each other only when one is lower on the screen: that one is nearer.
  // The sort keeps the order of the days where the depth is the same.
  const columns = drawn.sort((a, b) => a.depth - b.depth).map((entry) => entry.column);

  const gap = nameSize * 0.3;
  /**
   * A name at the middle of a front edge of a tile, the top of its letters a gap below it.
   * It runs to the side where that edge rises, so it never crosses a tile.
   */
  const nameAt = (
    text: string,
    week: number,
    row: number,
    side: -1 | 1,
    aside: number
  ): IsometricName => {
    const [x, y] = place(week, row);
    return {
      text,
      x: round(x + side * (halfWidth / 2 + aside)),
      y: round(y + 1.5 * halfHeight + gap + nameSize * 0.8),
      anchor: side > 0 ? 'start' : 'end',
    };
  };
  // The front edge along the weeks is on the right when the weeks rise, else on the left.
  const months = layout.months
    .filter((month) => month.week <= lastWeek)
    .map((month) => nameAt(month.label, month.week, 6, rising ? 1 : -1, 0));
  // The other front edge belongs to the nearest week that is drawn.
  const nearestWeek = rising ? firstWeek : lastWeek;
  const weekdays = WEEKDAYS.flatMap((text, weekday) =>
    weekday % 2 ? [nameAt(text, nearestWeek, rowOf(weekday), rising ? -1 : 1, gap)] : []
  );
  const reach = nameSize * NAME_REACH;
  const names = [...months, ...weekdays];
  return {
    columns,
    months,
    weekdays,
    room: [
      Math.min(...names.map((name) => (name.anchor === 'end' ? name.x - reach : name.x))),
      Math.min(top, ...names.map((name) => name.y - nameSize * 0.8)),
      Math.max(...names.map((name) => (name.anchor === 'end' ? name.x : name.x + reach))),
      Math.max(bottom, ...names.map((name) => name.y + nameSize * 0.2)),
    ],
  };
}

/**
 * The columns of the 3D view, seen from one of four sides (IsometricTurn).
 * A column's height follows the square root of its share of the busiest day, so one very busy
 * day does not flatten the rest. Days after today are left out.
 *
 * The names stand at the two front edges, where no column covers them: months along the weeks,
 * and weekdays at the nearest week. Which edge is in front follows the turn.
 */
export function isometricScene(
  layout: CalendarLayout,
  options: IsometricOptions = {}
): IsometricScene {
  const tile = options.tile ?? 16;
  const maxHeight = options.maxHeight ?? 64;
  const turn = options.turn ?? 0;
  const nameSize = options.nameSize ?? Math.round(tile * 0.55);
  const sizes = { halfWidth: tile / 2, halfHeight: tile / 4, maxHeight, nameSize };
  const side = isometricSide(layout, turn, sizes);
  const width = (layout.weeks + 7) * sizes.halfWidth;
  const height = maxHeight + (layout.weeks + 7) * sizes.halfHeight;
  // The room of the tallest column is empty unless that column stands at the back, and what
  // stands at the back depends on the side. The frame takes what the four sides need together.
  const rooms = TURNS.flatMap((other) => {
    const { room } = other === turn ? side : isometricSide(layout, other, sizes);
    return room ? [room] : [];
  });
  const frame = (): IsometricScene['view'] => {
    const left = Math.min(0, ...rooms.map((room) => room[0]));
    const top = Math.min(...rooms.map((room) => room[1])) - nameSize;
    const right = Math.max(width, ...rooms.map((room) => room[2]));
    const bottom = Math.max(...rooms.map((room) => room[3])) + nameSize;
    return [round(left), round(top), round(right - left), round(bottom - top)];
  };
  return {
    turn,
    width,
    height,
    columns: side.columns,
    months: side.months,
    weekdays: side.weekdays,
    nameSize,
    view: rooms.length ? frame() : [0, 0, width, height],
  };
}

function round(value: number): number {
  return Math.round(value * 100) / 100;
}
