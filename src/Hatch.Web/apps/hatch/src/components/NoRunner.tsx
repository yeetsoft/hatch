import { Link } from 'react-router-dom';
import { Button, EmptyState } from '@hatch/ui';

export function NoRunner() {
  return (
    <EmptyState
      message="You have no runner yet"
      action={
        <>
          <p className="text-muted">
            A conversation runs on a runner you own, on your own account, so the tokens it spends are yours.
          </p>
          <Button as={Link} to="/runner" variant="primary">
            Get the runner
          </Button>
        </>
      }
    />
  );
}
