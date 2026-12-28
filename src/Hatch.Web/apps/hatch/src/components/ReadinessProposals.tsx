import { Link } from 'react-router-dom';
import { agentsWords, askedWords, pitchPath, proposalsPath, sourceWords } from '../lib/pitches';
import type { ReadinessProposal } from '../types';

/** A project's waiting pitches at the foot of its rows, in the order the server ranked them. A row opens its pitch on
    Portfolio's Proposals view, where the yes and the no are. Nothing where none waits. */
export function ReadinessProposals({ proposals, more = 0 }: { proposals: ReadinessProposal[]; more?: number }) {
  if (proposals.length === 0) return null;

  return (
    <div className="hatch-readiness-proposals">
      <h3 className="hatch-readiness-proposals__head">Proposals</h3>
      <ul className="hatch-readiness-proposals__rows">
        {proposals.map((p) => {
          const agents = agentsWords(p.agents);
          const asked = askedWords(p.asked);

          return (
            <li key={p.id}>
              <Link className="hatch-readiness-proposal" to={pitchPath(p.id)}>
                {/* The title is somebody else's text: a text child, never markdown. */}
                <span className="hatch-readiness-proposal__title">{p.title}</span>
                <span className="hatch-readiness-proposal__about">
                  <span>{p.levelName}</span>
                  <span>{sourceWords(p)}</span>
                  {agents && <span>{agents}</span>}
                  {asked && <span>{asked}</span>}
                </span>
              </Link>
            </li>
          );
        })}
      </ul>
      {more > 0 && (
        <p className="hatch-readiness-proposals__more">
          <Link to={proposalsPath} className="hatch-readiness-link">
            {more} more under Proposals
          </Link>
        </p>
      )}
    </div>
  );
}
