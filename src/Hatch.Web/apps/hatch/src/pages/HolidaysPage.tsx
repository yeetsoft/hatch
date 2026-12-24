import { useEffect, useId, useState } from 'react';
import { Link } from 'react-router-dom';
import { Button, Card, HatchMark, PageHeader } from '@hatch/ui';
import {
  endTrying,
  HolidayContext,
  HOLIDAYS,
  holidayKept,
  holidayOn,
  keepHolidays,
  tryOn,
} from '@hatch/ui/holiday';
import type { HolidayAnswer } from '@hatch/ui/holiday';
import { getHolidays, patchHolidays } from '../api/client';
import { message } from '../lib/errors';
import { allBody, chosen, dateWords, defaultsBody, listedHolidays, looksBody, switchBody, UNHEARD, untilWords } from '../lib/holidayList';
import type { HolidaysBody } from '../lib/holidayList';
import { adminSettingEditable } from '../lib/hatchSettings';
import { useHolidayState } from '../lib/useHolidayState';
import { useMe } from '../lib/useMe';
import './HolidaysPage.css';

/** One look's bar, small: its own gradient and glow, with the egg in its costume. */
function Swatch({ id }: { id: string }) {
  return (
    <span className="hatch-holiday-swatch" data-look={id} aria-hidden="true">
      <HolidayContext.Provider value={id}>
        <HatchMark gradient="bar" size={28} />
      </HolidayContext.Provider>
    </span>
  );
}

export function HolidaysPage() {
  const { me, isAdmin } = useMe();
  const editable = adminSettingEditable(me, isAdmin);
  const state = useHolidayState();
  const { gearOn, trying, today } = state;

  const [answer, setAnswer] = useState<HolidayAnswer | null>(state.answer);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState<'looks' | 'year' | null>(null);
  const [error, setError] = useState<string | null>(null);
  const looksId = useId();

  useEffect(() => {
    let cancelled = false;
    getHolidays()
      .then((heard) => {
        if (cancelled) return;
        keepHolidays(heard);
        setAnswer(heard);
      })
      .catch((err) => {
        if (!cancelled) setError(message(err));
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const heard = answer !== null;
  const shown = answer ?? UNHEARD;

  /** One write. The switch stands on the last good answer, so a refusal leaves it where it was. */
  async function save(where: 'looks' | 'year', body: HolidaysBody) {
    setBusy(true);
    setSaved(null);
    try {
      const next = await patchHolidays(body);
      keepHolidays(next);
      setAnswer(next);
      setError(null);
      setSaved(where);
    } catch (err) {
      setError(message(err));
    } finally {
      setBusy(false);
    }
  }

  const rows = listedHolidays(today);
  const todays = holidayOn(today);
  const keptToday = todays !== null && holidayKept(todays);
  const tryingHoliday = trying === null ? null : (HOLIDAYS.find((holiday) => holiday.id === trying) ?? null);
  const locked = !editable || busy || !heard;

  const setAll = (on: boolean) => void save('year', allBody(rows, on));
  const defaults = () => void save('year', defaultsBody(shown));

  return (
    <div className="hatch-page hatch-holidays">
      <PageHeader
        title="Holidays"
        description="Hatch dresses in a look on the days people keep. An admin chooses which; each person's browser still decides its own day."
      />

      {error && <p className="text-danger">{error}</p>}

      <Card>
        <h2 className="hatch-section-title">Holiday looks</h2>
        {editable ? (
          <div className="hatch-holidays__looks">
            <label className="hatch-holidays__check">
              <input
                id={looksId}
                type="checkbox"
                checked={shown.enabled}
                disabled={locked}
                onChange={(event) => void save('looks', looksBody(event.target.checked))}
              />
              Holiday looks are on
            </label>
            {saved === 'looks' && (
              <span className="text-muted" role="status">
                Saved
              </span>
            )}
          </div>
        ) : (
          <>
            <p>{shown.enabled ? 'Holiday looks are on.' : 'Holiday looks are off.'}</p>
            <p className="text-muted">Only an admin can change this.</p>
          </>
        )}
        <p className="text-muted">
          Off keeps every choice below and puts no look on any page. <Link to="/docs/holidays">About holidays</Link>
        </p>
      </Card>

      {tryingHoliday ? (
        <Card>
          <h2 className="hatch-section-title">Today</h2>
          <div className="hatch-holidays__today">
            <Swatch id={tryingHoliday.id} />
            <p>
              {tryingHoliday.name}, in this tab only. Nobody else sees it and nothing is saved.
              {todays ? ` Today is really ${todays.name}.` : ''}
            </p>
            <Button onClick={() => endTrying()}>Take it off</Button>
          </div>
        </Card>
      ) : keptToday && todays ? (
        <Card>
          <h2 className="hatch-section-title">Today</h2>
          <div className="hatch-holidays__today">
            <Swatch id={todays.id} />
            <p>
              {gearOn
                ? `${todays.name}. Its look is on until midnight, by this browser's clock.`
                : `${todays.name}. Holiday looks are switched off in this browser, in the gear.`}
            </p>
          </div>
        </Card>
      ) : null}

      <Card>
        <div className="hatch-holidays__head">
          <h2 className="hatch-section-title">The year</h2>
          {editable && (
            <div className="hatch-holidays__bulk">
              <Button disabled={locked} onClick={() => setAll(true)}>
                All on
              </Button>
              <Button disabled={locked} onClick={() => setAll(false)}>
                All off
              </Button>
              <Button disabled={locked} onClick={defaults}>
                Defaults
              </Button>
              {saved === 'year' && (
                <span className="text-muted" role="status">
                  Saved
                </span>
              )}
            </div>
          )}
        </div>

        <ul className="hatch-holidays__list" data-dim={shown.enabled ? undefined : ''}>
          {rows.map(({ holiday, date, days }) => {
            const on = chosen(shown, holiday);
            const tried = trying === holiday.id;
            return (
              <li key={holiday.id} className="hatch-holidays__row" data-id={holiday.id}>
                <Swatch id={holiday.id} />
                <div className="hatch-holidays__name">
                  <strong>{holiday.name}</strong>
                  <span className="text-muted">
                    {holiday.kind === 'celebration' ? 'Celebration' : 'Observance: a quiet look'}
                  </span>
                </div>
                <span className="hatch-holidays__rule text-muted">{holiday.when}</span>
                <span className="hatch-holidays__when">
                  <span>{untilWords(days)}</span>
                  <span className="text-muted">{dateWords(date, today)}</span>
                </span>
                <Button
                  className="hatch-holidays__try"
                  aria-label={tried ? `Take ${holiday.name} off` : `Try ${holiday.name} on`}
                  onClick={() => (tried ? endTrying() : tryOn(holiday.id))}
                >
                  {tried ? 'Take it off' : 'Try it on'}
                </Button>
                {editable ? (
                  <label className="hatch-holidays-switch">
                    <input
                      type="checkbox"
                      role="switch"
                      aria-label={holiday.name}
                      checked={on}
                      disabled={locked}
                      onChange={(event) => void save('year', switchBody(holiday.id, event.target.checked))}
                    />
                    <span className="hatch-theme-picker__track" aria-hidden="true" />
                  </label>
                ) : (
                  <span className="hatch-holidays__word">{on ? 'On' : 'Off'}</span>
                )}
              </li>
            );
          })}
        </ul>
      </Card>
    </div>
  );
}
