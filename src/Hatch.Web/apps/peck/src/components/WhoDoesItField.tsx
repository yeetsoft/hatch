import type { ListMember, TodoFull } from '../keep/types';
import { NOBODY } from '../lib/askedByChoices';
import { myAgent } from '../lib/myAgent';
import { whoChoices, whoDoesIt } from '../lib/whoChoices';
import { ChosenField } from './ChosenField';

/** Who has the todo, as a button that opens the list's people and Nobody. `onSave` is given a person's id, or null for nobody. */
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
  const value = whoDoesIt(assignee, ownerName, myAgent(members, ownerName)?.id);

  return (
    <ChosenField
      name="Who does it"
      value={value}
      sheetTitle="Who does it"
      choices={whoChoices(members, assignee, ownerName)}
      onChoose={(id) => onSave(id === NOBODY ? null : id)}
    />
  );
}
