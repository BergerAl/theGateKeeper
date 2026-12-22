"use client"
import { PageGuard } from "../components/pageGuard";
import { CurrentVoteStandings } from "../components/currentVoteStandings";
import { NavigationTab } from "@/store/features/userSlice";

export default function ResultsPage() {
  return (
    <PageGuard tab={NavigationTab.Results}>
      <CurrentVoteStandings />
    </PageGuard>
  );
}
