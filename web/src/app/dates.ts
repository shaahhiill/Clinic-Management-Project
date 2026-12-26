/** Dates are "YYYY-MM-DD" and times "HH:MM:SS", as the API sends them. Both are local to the clinic. */
export type ISODate = `${number}${number}${number}${number}-${number}${number}-${number}${number}`;

const ZONE = 'Europe/London';
const parse = (date: string) => new Date(`${date}T00:00:00Z`);
const format = (options: Intl.DateTimeFormatOptions, timeZone = 'UTC') => new Intl.DateTimeFormat('en-GB', { ...options, timeZone });

const long = format({ day: 'numeric', month: 'short', year: 'numeric' });
const weekday = format({ weekday: 'short', day: 'numeric', month: 'short' });
const isoNow = new Intl.DateTimeFormat('en-CA', { timeZone: ZONE });

export const today = () => isoNow.format(new Date()) as ISODate;
export const addDays = (date: string, days: number) =>
  new Date(parse(date).getTime() + days * 86_400_000).toISOString().slice(0, 10) as ISODate;
export const monday = (date: string) => addDays(date, -((parse(date).getUTCDay() + 6) % 7));

/** 26 Dec 2026 */
export const showDate = (date: string) => long.format(parse(date));
/** Sat 26 Dec */
export const showDay = (date: string) => weekday.format(parse(date)).replace(',', '');
/** 09:00 */
export const showTime = (time: string) => time.slice(0, 5);

const when = new Intl.DateTimeFormat('en-GB', { timeZone: ZONE, day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
/** 26 Dec 2026, 15:20, from a full timestamp */
export const showWhen = (timestamp: string) => when.format(new Date(timestamp));
