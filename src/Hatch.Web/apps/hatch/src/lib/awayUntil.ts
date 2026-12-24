import type { Me } from '../types';
import { message } from './errors';

/**
 * The rules behind the Away card on the Settings page and the *away until*
 * text beside a member in the project dialog: how far ahead a person may be
 * away, how the date reads, and what pressing Save or Clear sends. No DOM, the
 * way lib/homeScreen.ts is, so each can be tested without a runner.
 */

/** The server's bound (PersonAway.MaxDays): the furthest ahead a person may say they are back. */
export const AWAY_MAX_DAYS = 60;

const pad = (n: number): string => String(n).padStart(2, '0');

/** A date as a `datetime-local` input reads it: local wall time to the minute, no zone. */
export function toLocalInput(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

/** The input's `min`: now, to the minute. A time inside this minute is already past by the time it is sent. */
export function awayMin(now: Date): string {
  return toLocalInput(now);
}

/** The input's `max`: now plus the bound, rounded down a minute so the server never refuses the edge. */
export function awayMax(now: Date): string {
  const edge = new Date(now.getTime() + AWAY_MAX_DAYS * 86_400_000);
  edge.setSeconds(0, 0);
  return toLocalInput(new Date(edge.getTime() - 60_000));
}

/** The instant the input's text means, as the server reads it, or null for a blank or unreadable box. */
export function awayInstant(value: string): string | null {
  if (value.trim() === '') return null;
  const at = new Date(value);
  return Number.isNaN(at.getTime()) ? null : at.toISOString();
}

/** A date the way a person says it: *2 January*, with the year added when it is not this year. */
export function awayDate(iso: string, now: Date = new Date()): string {
  const at = new Date(iso);
  const sameYear = at.getFullYear() === now.getFullYear();
  return at.toLocaleDateString('en-GB', sameYear ? { day: 'numeric', month: 'long' } : { day: 'numeric', month: 'long', year: 'numeric' });
}

/** What the person is: away until a date, or here. A time that has passed reads as here. */
export function awayLine(awayUntil: string | null | undefined, now: Date = new Date()): string {
  return awayUntil && new Date(awayUntil).getTime() > now.getTime() ? `Away until ${awayDate(awayUntil, now)}` : 'You are here';
}

/** Beside a member's name: *away until 2 January*, or nothing when they are not away. */
export function memberAwayText(awayUntil: string | null | undefined, now: Date = new Date()): string | null {
  return awayUntil && new Date(awayUntil).getTime() > now.getTime() ? `away until ${awayDate(awayUntil, now)}` : null;
}

/** What Save sends and what it does once answered; a refusal keeps what was typed, so only its sentence comes back. */
export async function saveAway(
  value: string,
  { put, announce }: { put: (until: string) => Promise<Me>; announce: () => void },
): Promise<{ saved: Me } | { error: string }> {
  const until = awayInstant(value);
  if (until === null) return { error: 'Pick the date and time you are back.' };
  try {
    const answer = await put(until);
    announce();
    return { saved: answer };
  } catch (err) {
    return { error: message(err) };
  }
}

/** What Clear sends and what it does once answered. */
export async function endAway(
  { clear, announce }: { clear: () => Promise<Me>; announce: () => void },
): Promise<{ saved: Me } | { error: string }> {
  try {
    const answer = await clear();
    announce();
    return { saved: answer };
  } catch (err) {
    return { error: message(err) };
  }
}
