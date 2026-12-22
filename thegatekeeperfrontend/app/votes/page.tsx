"use client"
import { PageGuard } from "../components/pageGuard";
import { VotingResultsTab } from "../components/userVotingsTab";
import { NavigationTab } from "@/store/features/userSlice";
import { useAbilities } from "../common/abilities";

export default function VotesPage() {
  const { accessToken } = useAbilities();
  return (
    <PageGuard tab={NavigationTab.UserVotings} requires="member">
      <VotingResultsTab accessToken={accessToken} />
    </PageGuard>
  );
}
