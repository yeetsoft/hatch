import { useState } from 'react';
import { Card, SegmentedControl, Text } from '@hatch/ui';
import { GalleryPage, GallerySection } from '../components/Gallery';

export function SegmentedControlPage() {
  const [view, setView] = useState('steer');
  const [reader, setReader] = useState('client');

  return (
    <GalleryPage
      title="Segmented control"
      blurb="A row of parts where one is in force: a mode, or a wording. Buttons with aria-pressed in a named group, so a screen reader hears which part is pressed."
    >
      <GallerySection
        title="Two parts"
        note="The part in force is raised out of the track on the card's own ground. A press acts at once, which is why these are buttons and not radios: arrowing along the row chooses nothing."
      >
        <Card>
          <div className="design-row">
            <SegmentedControl
              label="View"
              options={[
                { value: 'steer', label: 'Steer' },
                { value: 'report', label: 'Report' },
              ]}
              value={view}
              onSelect={setView}
            />
            <Text tone="muted">In force: {view}</Text>
          </div>
        </Card>
      </GallerySection>

      <GallerySection
        title="Stretched"
        note="Given a width, as this column and the phone's page header give it, the parts share it evenly."
      >
        <div className="design-stage design-stage--narrow">
          <div className="design-stage-page">
            <SegmentedControl
              label="Written for"
              options={[
                { value: 'client', label: 'Client' },
                { value: 'team', label: 'Team' },
              ]}
              value={reader}
              onSelect={setReader}
            />
          </div>
        </div>
      </GallerySection>
    </GalleryPage>
  );
}
