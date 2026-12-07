import type { ListMember, TodoFull } from '../keep/types';
import { ownAgentHas } from '../lib/agentOf';
import { NOBODY } from '../lib/askedByChoices';
import { whoChoices, whoDoesIt } from '../lib/whoChoices';
import { ChosenField } from './ChosenField';

/**
 * Who has the todo, as a button that opens the list's people and Nobody. `onSave` is given a person's id, or null for nobody.
 * While the reader's own agent has it, "Take it back" sits beside the button: it hands the todo to the reader.
 */
export function WhoDoesItField({
  assignee,
  members,
  ownerName,
  onSave,
}: {
  assignee: TodoFull['assignee'];
  members: readonly ListMember[];
  ownerName?: string;
  onSave: (personId: string | null) => void;
}) {
  const value = whoDoesIt(assignee, ownerName, members);
  const owner = members.find((member) => member.name === ownerName);

  return (
    <>
      <ChosenField
        name="Who does it"
        value={value}
        sheetTitle="Who does it"
        choices={whoChoices(members, assignee, ownerName)}
        onChoose={(id) => onSave(id === NOBODY ? null : id)}
      />
      {owner && ownAgentHas({ assignee }, members, ownerName) && (
        <button type="button" className="peck-who-take-back" onClick={() => onSave(owner.personId)}>
          Take it back
        </button>
      )}
    </>
  );
}
