import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ProjectClimbsControls } from './ProjectClimbsControls';

const render = (props: Partial<Parameters<typeof ProjectClimbsControls>[0]>) =>
  renderToStaticMarkup(
    <ProjectClimbsControls value="3" saved={3} canEdit noLadder={false} error={null} onChange={() => {}} {...props} />,
  );

describe('ProjectClimbsControls', () => {
  it('says climbs need a ladder only where there is none, to either reader', () => {
    for (const canEdit of [true, false]) {
      expect(render({ canEdit, noLadder: true })).toContain('Climbs need a ladder.');
      expect(render({ canEdit })).not.toContain('Climbs need a ladder.');
    }
  });

  it('shows a refusal beside the box, and keeps what was typed', () => {
    const html = render({ value: '101', error: 'areas climbing at once is 1 to 100' });
    expect(html).toContain('value="101"');
    expect(html).toContain('<p class="text-danger">areas climbing at once is 1 to 100</p>');
  });

  it('says area, not areas, for one', () => {
    expect(render({ canEdit: false, saved: 1 })).toContain('Up to 1 area climbs at once.');
  });
});
