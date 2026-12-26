import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { Text } from '@astryxdesign/core/Text';
import { Page } from '../../app/Page';
import { useSession } from '../../app/session';

export function Dashboard() {
  const { displayName, role, hasAuthenticator } = useSession();
  return (
    <Page title="Home">
      <Text>
        Signed in as {displayName} ({role}).
      </Text>
      {!hasAuthenticator && (
        <Banner
          status="info"
          title="Protect your account with an authenticator app"
          description="A code from your phone stops someone who knows your password from signing in."
          endContent={<Button label="Set up" href="/account" />}
        />
      )}
    </Page>
  );
}
