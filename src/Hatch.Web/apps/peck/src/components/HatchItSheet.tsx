import { useMemo, useState } from 'react';
import { keep, type KeptProject, type ShownTodo } from '../keep';
import { readChoice, TYPES, writeChoice } from '../lib/hatchItChoice';
import { useKeptProjects } from '../lib/useKeptProjects';
import { Sheet } from './Sheet';

/** What the sheet says it sends, so nobody wonders what leaves the list. */
export const SENDS_WORDS = 'The board sees the title and the description, and nothing else from this todo.';

/** What the sheet says where the phone holds no project to file into. */
export const NO_PROJECTS_WORDS = 'No projects to file into yet. Open Peck with signal once, and they appear here.';

/** What pressing Hatch it files: the project and type, the title trimmed, and the description where it is to be sent. */
export type Filing = { project: string; type: string; title: string; description?: string };

/**
 * What pressing Hatch it queues, or null while it cannot be: no project chosen, or a title with nothing in it.
 * The title is trimmed. The description is sent when the phone knows the todo's own notes (`todoDescription` is not
 * undefined), even if the person emptied it, so the board's ticket has what they left; or when they typed one.
 * Otherwise it is left out, and Hatch uses the todo's own.
 */
export function filingOf({
  project,
  type,
  title,
  description,
  todoDescription,
}: {
  project: string;
  type: string;
  title: string;
  description: string;
  todoDescription: string | undefined;
}): Filing | null {
  const trimmed = title.trim();
  if (project === '' || trimmed === '') return null;
  const notes = description.trim();
  return todoDescription !== undefined || notes !== '' ? { project, type, title: trimmed, description: notes } : { project, type, title: trimmed };
}

/** The label for a project in the choice: its name and its key, since two boards can share a name. */
export const projectLabel = (project: KeptProject): string => `${project.name} (${project.key})`;

/**
 * The form inside the sheet: a project (empty at first, until one is chosen), a type, a title and a description,
 * and the Hatch it button, off until `filingOf` has something to send. Pure, given what `HatchItSheet` holds, so it
 * can be read without opening the dialog. `projects` is undefined while the phone has not yet read them.
 */
export function HatchItForm({
  projects,
  project,
  type,
  title,
  description,
  todoDescription,
  onProject,
  onType,
  onTitle,
  onDescription,
  onSubmit,
}: {
  projects: readonly KeptProject[] | undefined;
  project: string;
  type: string;
  title: string;
  description: string;
  todoDescription: string | undefined;
  onProject: (key: string) => void;
  onType: (type: string) => void;
  onTitle: (text: string) => void;
  onDescription: (text: string) => void;
  onSubmit: () => void;
}) {
  const none = projects !== undefined && projects.length === 0;
  const ready = filingOf({ project, type, title, description, todoDescription }) !== null;

  return (
    <form
      className="peck-form peck-hatchit"
      onSubmit={(event) => {
        event.preventDefault();
        if (ready) onSubmit();
      }}
      noValidate
    >
      <label className="peck-field">
        <span className="peck-field-label">Project</span>
        <select className="peck-input peck-hatchit-select" name="project" value={project} disabled={none} onChange={(event) => onProject(event.target.value)}>
          {project === '' && <option value="">Choose a project</option>}
          {(projects ?? []).map((one) => (
            <option key={one.key} value={one.key}>
              {projectLabel(one)}
            </option>
          ))}
        </select>
      </label>
      {none && (
        <p className="peck-field-note" role="status">
          {NO_PROJECTS_WORDS}
        </p>
      )}
      <label className="peck-field">
        <span className="peck-field-label">Type</span>
        <select className="peck-input peck-hatchit-select" name="type" value={type} onChange={(event) => onType(event.target.value)}>
          {TYPES.map((one) => (
            <option key={one} value={one}>
              {one}
            </option>
          ))}
        </select>
      </label>
      <label className="peck-field">
        <span className="peck-field-label">Title</span>
        <input className="peck-input" type="text" name="title" autoComplete="off" value={title} onChange={(event) => onTitle(event.target.value)} />
      </label>
      <label className="peck-field">
        <span className="peck-field-label">Description</span>
        <textarea className="peck-input peck-hatchit-description" name="description" rows={4} value={description} placeholder="Optional" onChange={(event) => onDescription(event.target.value)} />
      </label>
      <p className="peck-field-note">{SENDS_WORDS}</p>
      <div className="peck-sheet-actions">
        <button type="submit" className="peck-button" disabled={!ready}>
          Hatch it
        </button>
      </div>
    </form>
  );
}

/**
 * The sheet Hatch it opens: a dialog titled Hatch it, over `todo`. It starts from the todo's title and notes and
 * from the project and type last filed into for `list` (none the first time, and `epic`). Pressing Hatch it queues
 * one `file` change, remembers the choice, shuts, and tells `onFiled`. It changes nothing on the todo, and the
 * ticket files when the change is sent, with signal or without.
 */
export function HatchItSheet({ todo, list, onClose, onFiled }: { todo: ShownTodo; list: string; onClose: () => void; onFiled?: () => void }) {
  const projects = useKeptProjects();
  const keys = (projects ?? []).map((one) => one.key);
  const remembered = useMemo(
    () => readChoice(list, keys),
    // `keys` is a fresh array each render; its contents are what matter.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [list, keys.join('\n')],
  );
  const [project, setProject] = useState<string | null>(null);
  const [type, setType] = useState<string | null>(null);
  const [title, setTitle] = useState(todo.title);
  const [description, setDescription] = useState(todo.description ?? '');

  const chosen = project ?? remembered.project ?? '';
  const chosenType = type ?? remembered.type;

  return (
    <Sheet title="Hatch it" onClose={onClose}>
      <HatchItForm
        projects={projects}
        project={chosen}
        type={chosenType}
        title={title}
        description={description}
        todoDescription={todo.description}
        onProject={setProject}
        onType={setType}
        onTitle={setTitle}
        onDescription={setDescription}
        onSubmit={() => {
          const filing = filingOf({ project: chosen, type: chosenType, title, description, todoDescription: todo.description });
          if (!filing) return;
          void keep.change({ kind: 'file', todo: todo.key, ...filing });
          writeChoice(list, filing.project, filing.type);
          onClose();
          onFiled?.();
        }}
      />
    </Sheet>
  );
}
