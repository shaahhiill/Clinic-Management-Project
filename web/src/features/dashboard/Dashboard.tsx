import { Banner } from '@astryxdesign/core/Banner';
import { Button } from '@astryxdesign/core/Button';
import { Text } from '@astryxdesign/core/Text';
import { useQuery } from '@tanstack/react-query';
import { api, call } from '../../api/client';
import { Page, Part } from '../../app/Page';
import { useCan, useSession } from '../../app/session';
import { Loaded } from '../../app/states';
import { PortalHome } from '../portal/Portal';
import { FollowUpTable } from '../referrals/FollowUps';

export function Dashboard() {
  const { displayName, role, hasAuthenticator } = useSession();
  const isClinical = useCan()('ReferralsRead');
  const isPatient = role === 'Patient';
  return (
    <Page title="Home">
      {isPatient ? (
        <PortalHome />
      ) : (
        <Text>
          Signed in as {displayName} ({role}).
        </Text>
      )}
      {!hasAuthenticator && (
        <Banner
          status="info"
          title="Protect your account with an authenticator app"
          description="A code from your phone stops someone who knows your password from signing in."
          endContent={<Button label="Set up" href="/account" />}
        />
      )}
      {isClinical && <MyFollowUps />}
    </Page>
  );
}

function MyFollowUps() {
  const mine = useQuery({ queryKey: ['follow-ups', 'mine'], queryFn: () => call(api.GET('/api/follow-ups/mine')) });
  return (
    <Part title="Your follow-ups due">
      <Loaded query={mine} rows={2}>
        {(items) => <FollowUpTable label="Your follow-ups due" items={items} empty="Nothing is due within a week" />}
      </Loaded>
    </Part>
  );
}
