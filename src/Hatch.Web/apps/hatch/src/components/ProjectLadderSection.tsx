import { useEffect, useRef } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { HOUSE_SCALE, LADDER_CHANGED, ladderClears, ladderStamp } from '../lib/ladderEditor';
import type { LadderEditor } from '../lib/useLadderEditor';
import type { LadderProposal } from '../types';

/**
 * The project dialog's Ladder part: the project's ladder as YAML in one box,
 * and the changes sessions have proposed to it. An owner edits the box, which
 * the dialog's own Save writes, and decides each proposal at once; anyone
 * else reads. A plain editor - the designed screen is HA-3867's.
 */
export function ProjectLadderSection({ editor, canEdit }: { editor: LadderEditor; canEdit: boolean }) {
  const { ladder, proposals } = editor;
  // A refusal lands under a tall box, away from the Save that asked for it: bring it into view.
  const faultsRef = useRef<HTMLUListElement>(null);
  useEffect(() => {
    if (editor.faults.length > 0) faultsRef.current?.scrollIntoView?.({ block: 'nearest' });
  }, [editor.faults]);
  return (
    <>
      <h2 className="hatch-section-title">Ladder</h2>
      <p className="hatch-section-hint text-muted">
        A ladder says what each of a product's nine readiness levels means for this project.{' '}
        <Link className="hatch-ladder-link" to="/docs/readiness#a-projects-ladder" target="_blank" rel="noreferrer">
          How a ladder is written
        </Link>
      </p>
      {editor.loadError && <p className="text-danger">{editor.loadError}</p>}
      {ladder === null && editor.loadError === null && <p className="text-muted">Reading the ladder.</p>}
      {ladder !== null && (
        <>
          <textarea
            className="hatch-ladder-box"
            aria-label="Ladder, as YAML"
            rows={40}
            spellCheck={false}
            autoCapitalize="off"
            autoCorrect="off"
            readOnly={!canEdit}
            value={editor.text}
            onChange={(e) => editor.setText(e.target.value)}
          />
          <p className="hatch-section-hint text-muted">{ladderStamp(ladder)}</p>
          {editor.faults.length > 0 && (
            <ul ref={faultsRef} className="hatch-ladder-faults text-danger" role="alert">
              {editor.faults.map((fault, i) => (
                <li key={i}>{fault}</li>
              ))}
            </ul>
          )}
          {editor.stale && (
            <p className="hatch-ladder-note text-danger" role="alert">
              {LADDER_CHANGED}{' '}
              <Button onClick={editor.reload}>Reload</Button>
            </p>
          )}
          {canEdit && ladderClears(editor.text, ladder) && (
            <p className="hatch-ladder-note">
              {HOUSE_SCALE}{' '}
              <Button variant="danger" loading={editor.clearing} onClick={editor.clear}>
                Clear the ladder
              </Button>
            </p>
          )}
          {!canEdit && <p className="text-muted">Only an owner may change the ladder.</p>}
          <ProposalList editor={editor} canEdit={canEdit} proposals={proposals} />
        </>
      )}
    </>
  );
}

function ProposalList({
  editor,
  canEdit,
  proposals,
}: {
  editor: LadderEditor;
  canEdit: boolean;
  proposals: LadderProposal[] | null;
}) {
  if (proposals === null) return null;
  return (
    <>
      <h3 className="hatch-section-title">Proposed changes</h3>
      {proposals.length === 0 && <p className="text-muted">Nothing is waiting.</p>}
      {proposals.length > 0 && (
        <ul className="hatch-ladder-proposals">
          {proposals.map((p) => (
            <li className="hatch-ladder-proposal" key={p.id}>
              <p>
                <strong>{p.author}</strong> proposed this on {new Date(p.createdAt).toLocaleDateString()}
                {p.issueKey && (
                  <>
                    {' '}
                    for{' '}
                    <Link className="hatch-ladder-link" to={`/issues/${p.issueKey}`} target="_blank" rel="noreferrer">
                      {p.issueKey}
                    </Link>
                  </>
                )}
                .
              </p>
              <p>{p.reason}</p>
              <details>
                <summary>The proposed ladder</summary>
                <pre className="hatch-ladder-yaml">{p.proposedYaml}</pre>
              </details>
              {p.outOfDate && <p className="text-muted">The ladder has changed since this was proposed.</p>}
              {canEdit && (
                <div className="hatch-form-actions">
                  {!p.outOfDate && (
                    <Button
                      variant="primary"
                      loading={editor.deciding === p.id}
                      disabled={editor.deciding !== null}
                      onClick={() => editor.approve(p.id)}
                    >
                      Approve
                    </Button>
                  )}
                  <Button disabled={editor.deciding !== null} onClick={() => editor.reject(p.id)}>
                    Reject
                  </Button>
                </div>
              )}
              {editor.refusals[p.id] && (
                <ul className="hatch-ladder-faults text-danger" role="alert">
                  {editor.refusals[p.id].map((line, i) => (
                    <li key={i}>{line}</li>
                  ))}
                </ul>
              )}
            </li>
          ))}
        </ul>
      )}
    </>
  );
}
