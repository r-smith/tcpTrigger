using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace tcpTrigger
{
    // Posts messages to webhooks, such as a Slack or Discord channel. The title is optional, and is shown in bold
    // or as the notification's title. Each method throws an exception if the request fails.
    internal static class WebhookSender
    {
        // How long to wait for each request.
        private const int TimeoutMilliseconds = 30000;

        // The most of a response that's read, in characters. Kept small enough that the buffer isn't a large object.
        private const int MaxResponseLength = 16384;

        // Where a redirect error keeps the full address it redirected to, in the exception's Data, for the GUI's test
        // send to show. The error's message leaves the address out, since it's logged.
        public const string RedirectAddressKey = "RedirectAddress";

        // The longest messages each platform accepts. Longer messages are cut short to fit.
        private const int DiscordMaxLength = 2000;
        private const int GoogleChatMaxLength = 4000;
        private const int NtfyMaxLength = 4000;
        private const int TeamsMaxLength = 20000;

        // Webex allows 7,439 bytes. This counts characters, so it's set lower to leave room for characters that take
        // more than one byte.
        private const int WebexMaxLength = 7000;

        // How error messages name the Custom platform, such as "The webhook returned an error".
        private const string CustomPlatform = "The webhook";

        // Where each platform's bot posts its messages.
        public const string SlackBotUrl = "https://slack.com/api/chat.postMessage";
        private const string DiscordBotUrl = "https://discord.com/api/v10/channels/{0}/messages";
        public const string WebexBotUrl = "https://webexapis.com/v1/messages";

        // Returns true if the URL is an absolute http or https URL.
        public static bool IsValidUrl(string url)
        {
            return Uri.TryCreate(url?.Trim(), UriKind.Absolute, out Uri uri)
                && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        }

        // Microsoft Teams, through a Workflows webhook. The message is posted as an Adaptive Card. Its text runs aren't
        // read as Markdown, so nothing needs escaping, and line breaks show as they are.
        public static void SendTeams(string url, string title, string message)
        {
            List<object> body = new List<object>();
            if (!string.IsNullOrWhiteSpace(title))
            {
                body.Add(CreateTextBlock(title.Trim(), isTitle: true));
            }
            body.Add(CreateTextBlock(Shorten(message, TeamsMaxLength), isTitle: false));

            PostJson(url, "Microsoft Teams", new Dictionary<string, object>
            {
                ["type"] = "message",
                ["attachments"] = new List<object>
                {
                    new Dictionary<string, object>
                    {
                        ["contentType"] = "application/vnd.microsoft.card.adaptive",
                        ["content"] = new Dictionary<string, object>
                        {
                            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
                            ["type"] = "AdaptiveCard",
                            ["version"] = "1.2",
                            ["body"] = body,
                            // Use the full width of the channel, so detection lines don't wrap as much.
                            ["msteams"] = new Dictionary<string, object> { ["width"] = "Full" }
                        }
                    }
                }
            });
        }

        // Slack, and Slack-compatible webhooks such as Mattermost and Rocket.Chat.
        public static void SendSlack(string url, string title, string message)
        {
            PostJson(url, "Slack", new Dictionary<string, object> { ["text"] = GetSlackText(title, message) });
        }

        // Slack, through a bot. The message is posted to the channel with the bot's token, formatted the same as a
        // webhook. Slack answers errors with HTTP 200 and "ok": false, so the response is checked.
        public static void SendSlackBot(string token, string channelId, string title, string message)
        {
            Dictionary<string, object> request = new Dictionary<string, object>
            {
                ["channel"] = channelId,
                ["text"] = GetSlackText(title, message)
            };
            string response = PostJson(SlackBotUrl, "Slack", request, GetBearerHeader(token), isBot: true);

            string error = GetSlackError(response);
            if (error != null)
            {
                string explanation = GetExplanation("Slack", true, error, 200);
                throw new WebException(explanation != null
                    ? $"Slack returned an error: {explanation}{Environment.NewLine}{Environment.NewLine}{error}"
                    : $"Slack returned an error: {error}");
            }
        }

        // Returns a Slack message, with the title in bold on its own line.
        private static string GetSlackText(string title, string message)
        {
            string text = EscapeSlack(message);
            if (!string.IsNullOrWhiteSpace(title))
            {
                text = $"*{EscapeSlack(title.Trim())}*\n{text}";
            }
            return text;
        }

        // Returns the error in a Slack API response, such as "channel_not_found", or null if it succeeded:
        //   {"ok": false, "error": "channel_not_found"}
        private static string GetSlackError(string responseText)
        {
            Dictionary<string, object> json;
            try
            {
                json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(responseText);
            }
            catch (Exception)
            {
                return "The response from Slack wasn't valid JSON.";
            }

            if (json != null && json.TryGetValue("ok", out object ok) && ok is bool isOk && isOk)
            {
                return null;
            }
            return json != null && json.TryGetValue("error", out object error) && error is string errorText
                ? errorText
                : "Slack didn't say what went wrong.";
        }

        public static void SendDiscord(string url, string title, string message)
        {
            PostJson(url, "Discord", GetDiscordRequest(title, message));
        }

        // Discord, through a bot. The message is posted to the channel with the bot's token, formatted the same as a
        // webhook. Discord takes the token with "Bot" in front instead of "Bearer".
        public static void SendDiscordBot(string token, string channelId, string title, string message)
        {
            Dictionary<string, string> headers = new Dictionary<string, string> { ["Authorization"] = $"Bot {token?.Trim()}" };
            PostJson(GetDiscordBotUrl(channelId), "Discord", GetDiscordRequest(title, message), headers, isBot: true);
        }

        // Returns where a Discord bot posts to the channel.
        public static string GetDiscordBotUrl(string channelId)
        {
            return string.Format(DiscordBotUrl, Uri.EscapeDataString(channelId?.Trim() ?? string.Empty));
        }

        // Returns a Discord message, with the title in bold on its own line.
        private static Dictionary<string, object> GetDiscordRequest(string title, string message)
        {
            string content = EscapeDiscord(message);
            if (!string.IsNullOrWhiteSpace(title))
            {
                content = $"**{EscapeDiscord(title.Trim())}**\n{content}";
            }
            return new Dictionary<string, object>
            {
                ["content"] = Shorten(content, DiscordMaxLength),
                // Don't let text such as @everyone in a hostname ping anyone.
                ["allowed_mentions"] = new Dictionary<string, object> { ["parse"] = new string[0] }
            };
        }

        public static void SendGoogleChat(string url, string title, string message)
        {
            string text = message;
            if (!string.IsNullOrWhiteSpace(title))
            {
                text = $"*{title.Trim()}*\n{text}";
            }
            PostJson(url, "Google Chat", new Dictionary<string, object> { ["text"] = Shorten(text, GoogleChatMaxLength) });
        }

        // ntfy takes the message as plain text, and the title in a header. The access token is optional, for topics
        // that need sign-in.
        public static void SendNtfy(string url, string token, string title, string message)
        {
            Dictionary<string, string> headers = string.IsNullOrWhiteSpace(token)
                ? new Dictionary<string, string>()
                : GetBearerHeader(token);
            if (!string.IsNullOrWhiteSpace(title))
            {
                headers["Title"] = EncodeHeader(title);
            }
            Post(url, "ntfy", "text/plain; charset=utf-8", Shorten(message, NtfyMaxLength), headers);
        }

        // Webex, through an Incoming Webhooks URL. The message is posted as Markdown, with the title in bold on its own
        // line.
        public static void SendWebex(string url, string title, string message)
        {
            PostJson(url, "Webex", new Dictionary<string, object> { ["markdown"] = GetWebexText(title, message) });
        }

        // Webex, through a bot. The message is posted to the room with the bot's token, formatted the same as a webhook.
        public static void SendWebexBot(string token, string roomId, string title, string message)
        {
            Dictionary<string, object> request = new Dictionary<string, object>
            {
                ["roomId"] = roomId,
                ["markdown"] = GetWebexText(title, message)
            };
            PostJson(WebexBotUrl, "Webex", request, GetBearerHeader(token), isBot: true);
        }

        // Returns a Webex message as Markdown, with the title in bold on its own line.
        private static string GetWebexText(string title, string message)
        {
            string text = message;
            if (!string.IsNullOrWhiteSpace(title))
            {
                text = $"**{title.Trim()}**\n\n{text}";
            }
            return Shorten(text, WebexMaxLength);
        }

        // Returns an Authorization header with the token, as most APIs take it.
        private static Dictionary<string, string> GetBearerHeader(string token)
        {
            return new Dictionary<string, string> { ["Authorization"] = $"Bearer {token?.Trim()}" };
        }

        // Returns an Adaptive Card block with the text in one run. The title is bold and larger.
        private static Dictionary<string, object> CreateTextBlock(string text, bool isTitle)
        {
            Dictionary<string, object> run = new Dictionary<string, object>
            {
                ["type"] = "TextRun",
                ["text"] = text
            };
            if (isTitle)
            {
                run["weight"] = "Bolder";
                run["size"] = "Medium";
            }
            return new Dictionary<string, object>
            {
                ["type"] = "RichTextBlock",
                ["inlines"] = new List<object> { run }
            };
        }

        // Custom: sends the body as it is, with the headers. Throws FormatException if the body isn't valid JSON.
        public static void SendCustom(string url, string body, IEnumerable<KeyValuePair<string, string>> headers)
        {
            try
            {
                new JavaScriptSerializer().DeserializeObject(body);
            }
            catch (ArgumentException)
            {
                throw new FormatException(
                    "The request body isn't valid JSON. Check that each variable that holds text is inside quotes, "
                    + "such as \"{SOURCE_HOSTNAME}\".");
            }
            Post(url, CustomPlatform, "application/json; charset=utf-8", body, headers);
        }

        private static string PostJson(
            string url, string platform, Dictionary<string, object> request, Dictionary<string, string> headers = null, bool isBot = false)
        {
            return Post(url, platform, "application/json", new JavaScriptSerializer().Serialize(request), headers, isBot);
        }

        // Posts the body and returns the response. If the request fails, throws an exception with the platform's error
        // message. A bot's errors are explained in terms of its token and channel, not a webhook URL.
        private static string Post(
            string url, string platform, string contentType, string body, IEnumerable<KeyValuePair<string, string>> headers, bool isBot = false)
        {
            if (!IsValidUrl(url))
            {
                throw new ArgumentException("The webhook URL isn't a valid http or https URL.");
            }

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url.Trim());
            request.Method = "POST";
            request.ContentType = contentType;
            request.Timeout = TimeoutMilliseconds;
            request.ReadWriteTimeout = TimeoutMilliseconds;

            // Redirects aren't followed, so the message, token, and custom headers only go to the configured address.
            request.AllowAutoRedirect = false;
            if (headers != null)
            {
                foreach (KeyValuePair<string, string> header in headers)
                {
                    SetHeader(request, header.Key, header.Value);
                }
            }

            byte[] bytes = Encoding.UTF8.GetBytes(body);
            using (Stream stream = request.GetRequestStream())
            {
                stream.Write(bytes, 0, bytes.Length);
            }

            try
            {
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    // A redirect comes back as a response, since it isn't followed.
                    int status = (int)response.StatusCode;
                    if (status >= 300)
                    {
                        throw CreateRedirectError(platform, request.RequestUri, response.Headers["Location"], status);
                    }

                    // Most platforms only need the success status. Slack's bot API puts its errors in the response.
                    return ReadText(response);
                }
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse response)
            {
                using (response)
                {
                    // The original exception isn't kept as the inner exception: its message only repeats the HTTP
                    // status, which the new message already has.
                    throw new WebException(GetErrorMessage(platform, isBot, ReadText(response), (int)response.StatusCode), ex.Status);
                }
            }
        }

        // Sets a header on the request. HttpWebRequest won't set Accept, Content-Type, or User-Agent directly, so
        // those go through its properties.
        private static void SetHeader(HttpWebRequest request, string name, string value)
        {
            switch (name.ToLowerInvariant())
            {
                case "accept":
                    request.Accept = value;
                    break;
                case "content-type":
                    request.ContentType = value;
                    break;
                case "user-agent":
                    request.UserAgent = value;
                    break;
                default:
                    request.Headers[name] = value;
                    break;
            }
        }

        // Returns the start of the response, up to MaxResponseLength characters. Platforms answer with a short message,
        // so a longer response is cut off rather than read whole.
        private static string ReadText(HttpWebResponse response)
        {
            using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                char[] buffer = new char[MaxResponseLength];
                int length = reader.ReadBlock(buffer, 0, buffer.Length);
                return new string(buffer, 0, length);
            }
        }

        // Returns the error for a redirect. Its message says how the address changed, without the address itself,
        // since a webhook URL can contain its token. For example, "Slack redirected the request to the same address
        // with a trailing slash added". The full address goes in the error's Data under RedirectAddressKey.
        private static WebException CreateRedirectError(string platform, Uri requested, string location, int statusCode)
        {
            Uri target = null;
            if (!string.IsNullOrEmpty(location))
            {
                Uri.TryCreate(requested, location, out target);
            }

            string change;
            if (target == null)
            {
                change = "another address";
            }
            else if (!string.Equals(target.Host, requested.Host, StringComparison.OrdinalIgnoreCase))
            {
                change = $"a different host, {target.Host}";
            }
            else if (target.AbsolutePath == requested.AbsolutePath + "/")
            {
                change = "the same address with a trailing slash added";
            }
            else if (requested.AbsolutePath == target.AbsolutePath + "/")
            {
                change = "the same address with the trailing slash removed";
            }
            else if (target.AbsolutePath == requested.AbsolutePath && target.Scheme != requested.Scheme)
            {
                change = $"the same address over {target.Scheme}";
            }
            else
            {
                change = "a different path on the same host";
            }
            WebException error = new WebException(
                $"{platform} redirected the request to {change} (HTTP {statusCode}), which tcpTrigger doesn't follow. "
                + "Update the URL to match.");
            if (target != null)
            {
                error.Data[RedirectAddressKey] = target.AbsoluteUri;
            }
            return error;
        }

        // Returns the platform's error message from an error response, with the HTTP status. Common errors start with
        // a plain explanation, in its own paragraph. If the response has no message, returns just the HTTP status.
        private static string GetErrorMessage(string platform, bool isBot, string responseText, int statusCode)
        {
            string message = GetResponseMessage(responseText);

            // A custom service's own message is shown as it is. tcpTrigger's explanations are written for the built-in
            // platforms, and could point the wrong way, such as a 404 for a record the API couldn't find.
            string explanation = platform == CustomPlatform && message != null
                ? null
                : GetExplanation(platform, isBot, message, statusCode);
            if (message == null)
            {
                return explanation != null
                    ? $"{platform} returned an error: {explanation} (HTTP {statusCode})"
                    : $"{platform} returned HTTP status {statusCode}.";
            }

            return explanation != null
                ? $"{platform} returned an error: {explanation}{Environment.NewLine}{Environment.NewLine}{message} (HTTP {statusCode})"
                : $"{platform} returned an error: {message} (HTTP {statusCode})";
        }

        // Returns the error message in a response, or null if there's none. Each platform puts it somewhere else:
        //   Discord:     {"message": "Unknown Webhook", "code": 10015}
        //   Google Chat: {"error": {"code": 404, "message": "...", "status": "NOT_FOUND"}}
        //   ntfy:        {"code": 40301, "http": 403, "error": "forbidden"}
        //   Slack:       plain text, such as "no_service"
        //   Webex:       {"message": "...", "errors": [{"description": "..."}], "trackingId": "..."}
        private static string GetResponseMessage(string responseText)
        {
            string text = responseText?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }

            try
            {
                Dictionary<string, object> json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
                if (json != null)
                {
                    json.TryGetValue("error", out object error);
                    if (error is Dictionary<string, object> details
                        && details.TryGetValue("message", out object detailsMessage) && detailsMessage is string detailsText)
                    {
                        return detailsText;
                    }
                    if (json.TryGetValue("message", out object message) && message is string messageText)
                    {
                        return messageText;
                    }
                    if (error is string errorText)
                    {
                        return errorText;
                    }
                }
                return null;
            }
            catch (Exception)
            {
                // Not JSON. Short plain text is the message, but not an HTML error page.
                return text.Length <= 200 && !text.StartsWith("<", StringComparison.Ordinal) ? text : null;
            }
        }

        // Returns a plain explanation of a common error, or null for any other error.
        private static string GetExplanation(string platform, bool isBot, string message, int statusCode)
        {
            if (isBot)
            {
                // Errors from Slack's bot API, which come in the response instead of as an HTTP status.
                switch (message)
                {
                    case "invalid_auth":
                    case "not_authed":
                    case "account_inactive":
                    case "token_revoked":
                    case "token_expired":
                        return "The bot token was rejected. Check that it's complete and the app is still installed.";
                    case "missing_scope":
                        return "The bot needs the chat:write scope. Add it in the app's OAuth & Permissions settings, "
                            + "then reinstall the app.";
                    case "channel_not_found":
                        return "The channel wasn't found. Check the channel ID, and that the bot has been added to the channel.";
                    case "not_in_channel":
                        return "The bot isn't in the channel. Add it to the channel.";
                    case "is_archived":
                        return "The channel is archived.";
                    case "msg_too_long":
                        return "The message is too large.";
                }

                // Errors by HTTP status. Webex calls a channel a space, and its ID a room ID. A Discord bot is added
                // to the server, and needs permission to post in the channel.
                switch (statusCode)
                {
                    case 401:
                        return "The bot token was rejected. Check that it's complete and the bot still exists.";
                    case 403:
                        if (platform == "Discord")
                        {
                            return "The bot isn't allowed to post there. Check that it's in the server, and can view the "
                                + "channel and send messages in it.";
                        }
                        return platform == "Webex"
                            ? "The bot isn't allowed to post there. Check that it's been added to the space."
                            : "The bot isn't allowed to post there. Check that it's been added to the channel.";
                    case 404:
                        if (platform == "Discord")
                        {
                            return "The channel wasn't found. Check the channel ID.";
                        }
                        return platform == "Webex"
                            ? "The room wasn't found. Check the room ID, and that the bot has been added to the space."
                            : "The channel wasn't found. Check the channel ID, and that the bot has been added to the channel.";
                }
            }

            switch (message)
            {
                case "no_service":
                case "no_team":
                case "invalid_token":
                case "channel_not_found":
                    return "The webhook wasn't found. It may have been removed, or the URL is wrong.";
                case "channel_is_archived":
                    return "The channel is archived.";
                case "action_prohibited":
                    return "A Slack admin has restricted this webhook.";
            }

            if (platform == "ntfy" && (statusCode == 401 || statusCode == 403))
            {
                return "Access was denied. If the topic needs sign-in, check that the access token is set and can publish to "
                    + "the topic.";
            }

            if (platform == "Microsoft Teams" && (statusCode == 401 || statusCode == 403))
            {
                return "The workflow only accepts requests from signed-in people. Create it from the "
                    + "\"Send webhook alerts to a channel\" template, which accepts any request sent to its URL.";
            }

            if (platform == CustomPlatform)
            {
                switch (statusCode)
                {
                    case 401:
                    case 403:
                        return "Access was denied. Check the URL, and any headers the service needs, such as Authorization.";
                    case 404:
                        return "Nothing was found at the URL. Check that it's correct.";
                }
            }

            switch (statusCode)
            {
                case 401:
                case 403:
                    return "Access was denied. Check that the URL is complete and the webhook still exists.";
                case 404:
                    return "The webhook wasn't found. It may have been removed, or the URL is wrong.";
                case 413:
                    return "The message is too large.";
                case 429:
                    return $"{platform} is limiting how often messages can be sent. Try again later, or raise the rate limit.";
            }
            return null;
        }

        // Slack treats &, <, and > as markup, such as <!channel> to ping a channel.
        private static string EscapeSlack(string text)
        {
            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        // Puts a backslash before each character Discord uses for formatting, so the text shows as it is.
        private static string EscapeDiscord(string text)
        {
            StringBuilder escaped = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if ("\\*_~`|>#[]".IndexOf(c) >= 0)
                {
                    escaped.Append('\\');
                }
                escaped.Append(c);
            }
            return escaped.ToString();
        }

        // HTTP headers can only hold ASCII text on one line. Other text is sent as UTF-8 in an RFC 2047 encoded word.
        private static string EncodeHeader(string text)
        {
            string line = text.Replace("\r", " ").Replace("\n", " ").Trim();
            foreach (char c in line)
            {
                if (c < 32 || c > 126)
                {
                    return "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(line)) + "?=";
                }
            }
            return line;
        }

        // Cuts text that's longer than maxLength, ending it with "...".
        private static string Shorten(string text, int maxLength)
        {
            if (text.Length <= maxLength)
            {
                return text;
            }

            int length = maxLength - 3;

            // Don't split an emoji or other character that takes two UTF-16 characters.
            if (char.IsHighSurrogate(text[length - 1]))
            {
                length--;
            }
            return text.Substring(0, length) + "...";
        }
    }
}
