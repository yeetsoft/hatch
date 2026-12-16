import { useState } from 'react';
import { Button, Field, Grid, Modal, ModalRow, Text } from '@hatch/ui';
import { GalleryPage, GallerySection, PhoneFrame } from '../components/Gallery';

/* Every modal here is the real one: it takes over the page, escape closes it,
   the scrim closes it, and focus goes in and comes back. A specimen drawn
   inline in the page could show the paint and none of that, and the behaviour
   is the part worth checking. */

type Which = 'short' | 'form' | 'long' | 'pinned' | 'title' | 'narrow' | 'wide' | 'console' | null;

/** How many dialogs the row specimen has open: none, two or three. */
type RowCount = 0 | 2 | 3;

export function ModalPage() {
  const [open, setOpen] = useState<Which>(null);
  const close = () => setOpen(null);
  const [rowOpen, setRowOpen] = useState<RowCount>(0);
  /** Closing one leaves the others, as in the row it is a specimen of. */
  const [shut, setShut] = useState<number[]>([]);
  const startRow = (count: RowCount) => {
    setShut([]);
    setRowOpen(count);
  };
  const shown = Array.from({ length: rowOpen }, (_, i) => i).filter((i) => !shut.includes(i));

  return (
    <GalleryPage
      title="Modal"
      blurb="The dialog. Admin had this as its own component and it moved here whole — plus the three things it was missing: a dialog role, focus that goes in and comes back, and an escape key that works from inside an input."
    >
      <GallerySection
        title="At phone width"
        note="An iframe, not a narrowed box: the sheet rule is a real @media (max-width: 40rem), which reads this frame's own width. Open any dialog inside it — it rises from the bottom, full width, and the page behind it does not scroll while it's open."
      >
        <PhoneFrame slug="modal" title="Modal at phone width" />
      </GallerySection>

      <GallerySection
        title="Open one"
        note="Then press Escape, or click the scrim, or tab around inside. When it closes, focus returns to the button that opened it — before this, a keyboard user pressed Tab after closing and walked the page from the top."
      >
        <div className="design-row">
          <Button variant="primary" onClick={() => setOpen('short')}>
            A confirmation
          </Button>
          <Button onClick={() => setOpen('form')}>A form</Button>
          <Button onClick={() => setOpen('long')}>Long content</Button>
          <Button onClick={() => setOpen('title')}>A long title</Button>
          <Button onClick={() => setOpen('narrow')}>Narrow width</Button>
          <Button onClick={() => setOpen('wide')}>Wide width</Button>
        </div>
      </GallerySection>

      <GallerySection
        title="Actions that cannot scroll away"
        note="Given a footer, the panel stops scrolling and the body scrolls inside it. The two dozen lines below move; the two buttons do not, at any window height. Without a footer the panel is the scroller it has always been, which is what the four other specimens here still are."
      >
        <div className="design-row">
          <Button onClick={() => setOpen('pinned')}>Long content, pinned actions</Button>
        </div>
      </GallerySection>

      <GallerySection
        title="The console tone"
        note="`tone=&quot;console&quot;` paints the panel on the dark console ground with its own ink, line, dim and glow tokens, in both themes: the head and foot are ruled in --console-line, the close control is --console-dim and lights --console-glow on hover and focus. It is for a dialog whose content is drawn for that ground; the palette configurator is the first."
      >
        <div className="design-row">
          <Button onClick={() => setOpen('console')}>A console dialog</Button>
        </div>
      </GallerySection>

      <GallerySection
        title="Side by side"
        note="A ModalRow is one overlay with the dialogs in a row on it: they share the width equally, none wider than a lone dialog, and the row scrolls sideways before it squeezes one under 24rem. Escape closes the dialog that holds focus, else the last; the scrim closes one only when it is the only one open. The button on the scrim is the row's `after`."
      >
        <div className="design-row">
          <Button onClick={() => startRow(2)}>A row of two</Button>
          <Button onClick={() => startRow(3)}>A row of three</Button>
        </div>
      </GallerySection>

      <GallerySection
        title="What it is not"
        note="Not a full focus trap. That wants either <dialog>'s top-layer behaviour or a well-tested library, and choosing between those is a bigger decision than the primitives phase gets to make. Focus starts inside and returns; Tab can still leave. It is written down in the plan rather than left to be discovered."
      >
        <Text tone="muted">
          Nothing to see here — this section is the note.
        </Text>
      </GallerySection>

      <ModalRow
        open={shown.length > 0}
        onScrimClick={shown.length === 1 ? () => setShut([0, 1, 2]) : undefined}
        after={
          rowOpen === 2 && shown.length > 0 ? (
            <Button onClick={() => setRowOpen(3)}>Another dialog</Button>
          ) : null
        }
      >
        {[0, 1, 2].map((i) => (
          <Modal
            key={i}
            open={shown.includes(i)}
            onClose={() => setShut((was) => [...was, i])}
            title={`Draft ${i + 1}`}
          >
            <Field label="Title">
              <input type="text" placeholder={`Draft ${i + 1}`} />
            </Field>
            <Text tone="muted" className="design-modal-note">
              Each is its own dialog: type here, close another, and this keeps what you typed.
            </Text>
            <div className="design-row design-row--top">
              <Button variant="primary" onClick={() => setShut((was) => [...was, i])}>
                File it
              </Button>
              <Button onClick={() => setShut((was) => [...was, i])}>Cancel</Button>
            </div>
          </Modal>
        ))}
      </ModalRow>

      <Modal open={open === 'short'} onClose={close} title="Delete this album?">
        <Text tone="muted">Its 214 photos stay on disk. Only the album goes.</Text>
        <div className="design-row design-row--top">
          <Button variant="danger" onClick={close}>
            Delete album
          </Button>
          <Button onClick={close}>Keep it</Button>
        </div>
      </Modal>

      <Modal open={open === 'form'} onClose={close} title="Add a calendar">
        <Grid cols={2}>
          <Field label="Display name">
            <input type="text" placeholder="Household" />
          </Field>
          <Field label="Feed URL" hint="An .ics URL the server can reach.">
            <input type="text" placeholder="https://calendar.example/feed.ics" />
          </Field>
        </Grid>
        <div className="design-row design-row--top">
          <Button variant="primary" onClick={close}>
            Add calendar
          </Button>
          <Button onClick={close}>Cancel</Button>
        </div>
        <Text tone="muted" className="design-modal-note">
          Escape closes this from inside the input too — the key is bound to the document, not to the window.
        </Text>
      </Modal>

      <Modal open={open === 'long'} onClose={close} title="Discovery log">
        <div className="design-stack">
          {Array.from({ length: 24 }, (_, index) => (
            <Text key={index} tone="muted">
              192.0.2.{index + 10} answered on mDNS and matched no adapter in the catalogue.
            </Text>
          ))}
        </div>
        <div className="design-row design-row--top">
          <Button onClick={close}>Close</Button>
        </div>
        <Text tone="muted" className="design-modal-note">
          The panel scrolls; the page behind it does not move. The panel caps at the viewport height less one
          spacing rung, so the scrim is visible above and below it and there is somewhere to click out.
        </Text>
      </Modal>

      <Modal
        open={open === 'pinned'}
        onClose={close}
        title="Discovery log"
        footer={
          <div className="design-row">
            <Button variant="primary" onClick={close}>
              Adopt all 24
            </Button>
            <Button onClick={close}>Close</Button>
          </div>
        }
      >
        <div className="design-stack">
          {Array.from({ length: 24 }, (_, index) => (
            <Text key={index} tone="muted">
              192.0.2.{index + 10} answered on mDNS and matched no adapter in the catalogue.
            </Text>
          ))}
        </div>
      </Modal>

      <Modal
        open={open === 'title'}
        onClose={close}
        title="Regenerate the provisioning token for every unpaired panel"
      >
        <Text tone="muted">
          A long title wraps and pushes the close control down with it. The close stays where it started, at
          the top right, because a control that moves to the middle of a heading is a control nobody finds
          twice.
        </Text>
        <div className="design-row design-row--top">
          <Button onClick={close}>Close</Button>
        </div>
      </Modal>

      <Modal
        open={open === 'console'}
        onClose={close}
        title="Tune the theme"
        tone="console"
        width="narrow"
        footer={
          <div className="design-row">
            <Button onClick={close}>Revert</Button>
            <Button variant="primary" onClick={close}>
              Apply
            </Button>
          </div>
        }
      >
        <Text tone="muted">
          The ground, the ink, the rule under the head and over the foot, and the close control all come from the
          --console tokens. Tab to the close control to see its glow.
        </Text>
      </Modal>

      <Modal open={open === 'narrow'} onClose={close} title="Claude usage" width="narrow">
        <Text tone="muted">
          520px rather than the house 720px — a reading measure for the usage panel's own rows, not a general
          dialog width.
        </Text>
        <div className="design-row design-row--top">
          <Button onClick={close}>Close</Button>
        </div>
      </Modal>

      <Modal open={open === 'wide'} onClose={close} title="Merge trains" width="wide">
        <Text tone="muted">
          1120px at most, and the whole width of a screen narrower than that — for a dialog that lays several
          things side by side, like the merge trains. A phone gets it full width, as every dialog does.
        </Text>
        <div className="design-row design-row--top">
          <Button onClick={close}>Close</Button>
        </div>
      </Modal>
    </GalleryPage>
  );
}
