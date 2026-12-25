using TheGateKeeper.Server.InfrastructureService;
using TheGateKeeper.Server.Keycloak;
using TheGateKeeper.Server.Logging;

namespace TheGateKeeper.Server.Feedback
{
    /// <summary>
    /// Sends push messages about reports. The methods return at once and never throw: the messages are sent in the
    /// background, so a slow or failing push service does not matter to the request. The texts show on lock screens and
    /// therefore say nothing about the report. Nobody gets a message about what they did themselves.
    /// </summary>
    internal interface IFeedbackNotifier
    {
        void ReportSent(string senderId);

        void ReportAnswered(string senderId, string adminId);
    }

    internal sealed class FeedbackNotifier(IWebPushNotificationService push, IKeycloakAdminClient keycloak, ILogger<FeedbackNotifier> logger) : IFeedbackNotifier
    {
        private const string Title = "The GateKeeper";
        private const string PageAddress = "/feedback/";

        public void ReportSent(string senderId) => RunInBackground(async () =>
        {
            var subscribers = (await push.GetSubscribedUserIdsAsync(CancellationToken.None).ConfigureAwait(false)).Where(id => id != senderId).ToList();
            if (subscribers.Count == 0)
            {
                return;
            }

            // Without Keycloak nobody knows who is an admin. Then nobody gets the message, instead of everybody.
            var admins = await keycloak.FindAdminsAsync(subscribers, CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(admins.Select(id => SendAsync(id, "There is a new report."))).ConfigureAwait(false);
        });

        public void ReportAnswered(string senderId, string adminId)
        {
            if (senderId != adminId)
            {
                RunInBackground(() => SendAsync(senderId, "There is an answer to your report."));
            }
        }

        private Task SendAsync(string userId, string body) => push.SendNotificationToUserAsync(userId, Title, body, url: PageAddress);

        private void RunInBackground(Func<Task> send) => _ = Task.Run(async () =>
        {
            try
            {
                await send().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.FeedbackNotificationFailed(ex);
            }
        });
    }
}
