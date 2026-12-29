"use client"
import { FeedbackPage } from "../components/feedback/feedbackPage";
import { PageGuard } from "../components/pageGuard";

export default function Feedback() {
    return (
        <PageGuard requires="member" loginPrompt="Please log in to see your feedback.">
            <FeedbackPage />
        </PageGuard>
    );
}
