// Copyright (c) Cingulara LLC 2025 and Tutela LLC 2025. All rights reserved.
// Licensed under the GNU GENERAL PUBLIC LICENSE Version 3, 29 June 2007 license. See LICENSE file in the project root for full license information.
using System;
using System.Collections.Generic;
using NATS.Client.Core;
using NATS.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NLog.Config;
using openrmf_msg_score.Models;
using openrmf_msg_score.Classes;
using openrmf_msg_score.Data;
using Newtonsoft.Json;

using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace openrmf_msg_score
{
    class Program
    {
        static async Task Main(string[] args)
        {
            // Configure MongoDB GUID serialization for legacy compatibility
            BsonSerializer.RegisterSerializer(new GuidSerializer(GuidRepresentation.CSharpLegacy));
            LogManager.Configuration = new XmlLoggingConfiguration($"{AppContext.BaseDirectory}nlog.config");

            var logger = LogManager.GetLogger("openrmf-msg-score");
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LOGLEVEL"))) // default
                LogManager.Configuration.Variables["logLevel"] = "Warn";
            else if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LOGLEVEL"))) {
                switch (Environment.GetEnvironmentVariable("LOGLEVEL"))
                {
                    case "5":
                        LogManager.Configuration.Variables["logLevel"] = "Critical";
                        break;
                    case "4":
                        LogManager.Configuration.Variables["logLevel"] = "Error";
                        break;
                    case "3":
                        LogManager.Configuration.Variables["logLevel"] = "Warn";
                        break;
                    case "2":
                        LogManager.Configuration.Variables["logLevel"] = "Info";
                        break;
                    case "1":
                        LogManager.Configuration.Variables["logLevel"] = "Debug";
                        break;
                    case "0":
                        LogManager.Configuration.Variables["logLevel"] = "Trace";
                        break;
                    default:
                        LogManager.Configuration.Variables["logLevel"] = "Warn";
                        break;
                }
            }
            LogManager.ReconfigExistingLoggers();

            await using var c = RecordGenerator.GetNATSClient();
            await c.ConnectAsync();
            using var shutdown = new CancellationTokenSource();
            Console.CancelKeyPress += (sender, eventArgs) =>
            {
                eventArgs.Cancel = true;
                shutdown.Cancel();
            };

            // Setup a new Score record based on a new checklist uploaded
            // This is called from the Upload API to say "hey I have a new checklist, score it"
            Func<NatsMsg<byte[]>, Task> newChecklistScore = async message =>
            {
                try {
                    // print the message
                    logger.Info("New NATS subject: {0}", message.Subject);
                    logger.Info("New NATS data: {0}",Encoding.UTF8.GetString(message.Data));
                    Artifact checklist = await GetChecklist(c, Encoding.UTF8.GetString(message.Data));
                    if (checklist != null) {
                        Score score = ScoringEngine.ScoreChecklistString(checklist.rawChecklist);
                        score.systemGroupId = checklist.systemGroupId;
                        score.stigType = checklist.stigType;
                        score.stigRelease = checklist.stigRelease;
                        score.artifactId = GetInternalId(Encoding.UTF8.GetString(message.Data));
                        score.hostName = checklist.hostName;
                        score.created = DateTime.Now;
                        logger.Info("Saving new score for artifactId {0}", score.artifactId.ToString());
                        await score.SaveScore();
                        logger.Info("Score successfully saved for artifactId {0}", score.artifactId.ToString());
                    }
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error saving new scoring information for artifactId {0}", Encoding.UTF8.GetString(message.Data));
                }
            };

            // Setup an updated Score record based on an updated checklist uploaded
            // This is called from the Upload API to say "hey I have an updated checklist, you may want to update your scoring"
            Func<NatsMsg<byte[]>, Task> updateChecklistScore = async message =>
            {
                try {
                    // print the message
                    logger.Info("New NATS subject: {0}", message.Subject);
                    logger.Info("New NATS data: {0}",Encoding.UTF8.GetString(message.Data));
                    Artifact checklist = await GetChecklist(c, Encoding.UTF8.GetString(message.Data));
                    if (checklist != null) {
                        Score score = ScoringEngine.ScoreChecklistString(checklist.rawChecklist);   
                        score.systemGroupId = checklist.systemGroupId;
                        score.stigType = checklist.stigType;
                        score.stigRelease = checklist.stigRelease;
                        score.created = checklist.created;
                        score.artifactId = GetInternalId(Encoding.UTF8.GetString(message.Data));
                        score.hostName = checklist.hostName;
                        score.updatedOn = DateTime.Now;
                        logger.Info("Saving updated score for artifactId {0}", score.artifactId.ToString());
                        await score.UpdateScore();
                        logger.Info("Score successfully updated for artifactId {0}", score.artifactId.ToString());
                    }
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error saving updated scoring information for artifactId {0}", Encoding.UTF8.GetString(message.Data));
                }
            };

            // Setup an updated Score record based on an updated vulnerability record uploaded
            // This is called from the Upload API to say "hey I have an updated checklist, you may want to update your scoring"
            Func<NatsMsg<byte[]>, Task> updateSingleVulnerabilityScore = async message =>
            {
                try {
                    // print the message
                    logger.Info("New NATS subject: {0}", message.Subject);
                    logger.Info("New NATS data: {0}",Encoding.UTF8.GetString(message.Data));
                    Dictionary<string, string> vulnAttributes = JsonConvert.DeserializeObject<Dictionary<string, string>>(Compression.DecompressString(Encoding.UTF8.GetString(message.Data)));
                    if (vulnAttributes != null) {
                        Artifact checklist = await GetChecklist(c, vulnAttributes["artifactId"]);
                        if (checklist != null) {
                            Score score = ScoringEngine.ScoreChecklistString(checklist.rawChecklist);   
                            score.systemGroupId = checklist.systemGroupId;
                            score.stigType = checklist.stigType;
                            score.stigRelease = checklist.stigRelease;
                            score.created = checklist.created;
                            score.artifactId = GetInternalId(vulnAttributes["artifactId"]);
                            score.hostName = checklist.hostName;
                            score.updatedOn = DateTime.Now;
                            score.updatedBy = Guid.Parse(vulnAttributes["updatedBy"]);
                            logger.Info("Saving updated score for artifactId {0}", score.artifactId.ToString());
                            await score.UpdateScore();
                            logger.Info("Score successfully updated for artifactId {0}", score.artifactId.ToString());
                        }
                    }
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error saving updated scoring information for artifactId {0}", Encoding.UTF8.GetString(message.Data));
                }
            };

            // Delete the score record and clean up the data
            // This is called from the Save API to say "hey I just deleted a checklist, clean up the scoring record"
            Func<NatsMsg<byte[]>, Task> deleteChecklistScore = async message =>
            {
                try {
                    // print the message
                    logger.Info(message.Subject);
                    logger.Info(Encoding.UTF8.GetString(message.Data));
                    Score score = new Score();
                    score.artifactId = GetInternalId(Encoding.UTF8.GetString(message.Data));
                    logger.Info("Deleting score for artifactId {0}", score.artifactId.ToString());
                    await score.RemoveScore();
                    logger.Info("Score deleted successfully for artifactId {0}", score.artifactId.ToString());
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error deleting scoring information for artifactId {0}", Encoding.UTF8.GetString(message.Data));
                }
            };

            // Respond to a request to read the score
            // Called from the Read API when someone downloads a system checklist listing with the scores in it
            Func<NatsMsg<byte[]>, Task> readChecklistScore = async message =>
            {
                try {
                    logger.Info("OpenRMF Score Client: {0}", message.Subject);
                    logger.Info("Score for Artifact: {0}",Encoding.UTF8.GetString(message.Data));
                    if (!string.IsNullOrEmpty(Encoding.UTF8.GetString(message.Data))) {
                        Score score = new Score();
                        Settings s = new Settings();
                        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBTYPE")) || Environment.GetEnvironmentVariable("DBTYPE").ToLower() == "mongo") {
                            s.ConnectionString = Environment.GetEnvironmentVariable("DBCONNECTION");
                            s.Database = Environment.GetEnvironmentVariable("DB");
                        }
                        ScoreRepository _scoreRepo = new ScoreRepository(s);
                        logger.Info("Retrieving Score for artifactId {0}", score.artifactId.ToString());
                        score = await _scoreRepo.GetScorebyArtifact(Encoding.UTF8.GetString(message.Data));
                        string msg = "";
                        if (score != null) {
                            // put into a JSON string
                            msg = JsonConvert.SerializeObject(score);
                        } 
                        else {
                            msg = JsonConvert.SerializeObject(new Score());
                        }
                        // send the reply back to the calling request
                        await c.PublishAsync(message.ReplyTo, Encoding.UTF8.GetBytes(Compression.CompressString(msg)));
                        // flush the line
                        await c.PingAsync();
                        logger.Info("Score successfully sent back for artifactId {0}", Encoding.UTF8.GetString(message.Data));
                    }
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error reading scoring information for artifactId {0}", Encoding.UTF8.GetString(message.Data));
                }
            };

            // Respond to a request to read the score
            // Called from the Read API when someone downloads a system checklist listing with the scores in it
            Func<NatsMsg<byte[]>, Task> readSystemScores = async message =>
            {
                try {
                    logger.Info("OpenRMF Score Client: {0}", message.Subject);
                    logger.Info("Getting Scores for System: {0}",Encoding.UTF8.GetString(message.Data));
                    if (!string.IsNullOrEmpty(Encoding.UTF8.GetString(message.Data))) {
                        IEnumerable<Score> scores;
                        Settings s = new Settings();
                        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBTYPE")) || Environment.GetEnvironmentVariable("DBTYPE").ToLower() == "mongo") {
                            s.ConnectionString = Environment.GetEnvironmentVariable("DBCONNECTION");
                            s.Database = Environment.GetEnvironmentVariable("DB");
                        }
                        ScoreRepository _scoreRepo = new ScoreRepository(s);
                        logger.Info("Retrieving Score for system {0}", Encoding.UTF8.GetString(message.Data));
                        scores = await _scoreRepo.GetSystemScores(Encoding.UTF8.GetString(message.Data));
                        string msg = "";
                        if (scores != null) {
                            // put into a JSON string
                            msg = JsonConvert.SerializeObject(scores);
                        } 
                        else {
                            msg = JsonConvert.SerializeObject(new List<Score>());
                        }
                        // send the reply back to the calling request
                        await c.PublishAsync(message.ReplyTo, Encoding.UTF8.GetBytes(Compression.CompressString(msg)));
                        // flush the line
                        await c.PingAsync();
                        logger.Info("System Score Listing successfully sent back for system {0}", Encoding.UTF8.GetString(message.Data));
                    }
                }
                catch (Exception ex) {
                    // log it here
                    logger.Error(ex, "Error reading scoring information for system {0}", Encoding.UTF8.GetString(message.Data));
                }
            };

            logger.Info("setting up the OpenRMF new score subscriptions");
            await using var asyncNew = await c.Connection.SubscribeCoreAsync<byte[]>("openrmf.checklist.save.new");
            logger.Info("setting up the OpenRMF update score subscriptions");
            await using var asyncUpdate = await c.Connection.SubscribeCoreAsync<byte[]>("openrmf.checklist.save.update");
            logger.Info("Report Message Client: setting up the OpenRMF update single vulnerability subscriptions");
            await using var asyncVulnerabilityUpdate = await c.Connection.SubscribeCoreAsync<byte[]>("openrmf.checklist.save.vulnerability.update");
            logger.Info("setting up the OpenRMF delete score subscriptions");
            await using var asyncDelete = await c.Connection.SubscribeCoreAsync<byte[]>("openrmf.checklist.delete");
            logger.Info("setting up the OpenRMF score read subscription");
            await using var asyncRead = await c.Connection.SubscribeCoreAsync<byte[]>("openrmf.score.read");
            logger.Info("setting up the OpenRMF score read subscription");
            await using var asyncSystemRead = await c.Connection.SubscribeCoreAsync<byte[]>("openrmf.scores.system");
            await c.PingAsync();
            logger.Info("OpenRMF subscriptions set successfully!");
            try
            {
                await Task.WhenAll(
                    ProcessMessages(asyncNew, newChecklistScore, shutdown, logger),
                    ProcessMessages(asyncUpdate, updateChecklistScore, shutdown, logger),
                    ProcessMessages(asyncVulnerabilityUpdate, updateSingleVulnerabilityScore, shutdown, logger),
                    ProcessMessages(asyncDelete, deleteChecklistScore, shutdown, logger),
                    ProcessMessages(asyncRead, readChecklistScore, shutdown, logger),
                    ProcessMessages(asyncSystemRead, readSystemScores, shutdown, logger));
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                logger.Info("Shutting down NATS subscriptions");
            }
        }

        internal static async Task ProcessMessages(INatsSub<byte[]> subscription, Func<NatsMsg<byte[]>, Task> handler, CancellationTokenSource shutdown, Logger logger)
        {
            try
            {
                await foreach (var message in subscription.Msgs.ReadAllAsync(shutdown.Token))
                {
                    try
                    {
                        message.EnsureSuccess();
                        await handler(message);
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "Error processing NATS message on {0}", message.Subject);
                    }
                }
                if (!shutdown.IsCancellationRequested)
                    throw new InvalidOperationException("NATS subscription ended unexpectedly");
            }
            finally
            {
                shutdown.Cancel();
            }
        }

        /// <summary>
        /// Turn the string ID into the ObjectId of a database key record
        /// </summary>
        /// <param name="id">The string id for the database to turn into an object for use</param>
        /// <returns>An objectID for the string ID to use in the database</returns>
        private static ObjectId GetInternalId(string id)
        {
            ObjectId internalId;
            if (!ObjectId.TryParse(id, out internalId))
                internalId = ObjectId.Empty;
            return internalId;
        }

        /// <summary>
        /// Return a checklist record based on the ID requested. Uses a request/reply 
        /// method to get a checklist and then score it.
        /// </summary>
        /// <param name="conn">The database connection</param>
        /// <param name="id">The id of the checklist record to return</param>
        /// <returns>A checklist record, if found</returns>
        private static async Task<Artifact> GetChecklist(NatsClient conn, string id){
            try {
                var reply = await conn.RequestAsync<byte[], byte[]>("openrmf.checklist.read", Encoding.UTF8.GetBytes(id),
                    replyOpts: new NatsSubOpts { Timeout = TimeSpan.FromSeconds(10), ThrowIfNoResponders = true });
                reply.EnsureSuccess();
                if (reply.Data == null || reply.Data.Length == 0)
                    throw new InvalidOperationException("Checklist response was empty");
                return JsonConvert.DeserializeObject<Artifact>(Compression.DecompressString(Encoding.UTF8.GetString(reply.Data)));
            }
            catch (Exception ex) {
                Console.WriteLine(string.Format("openrmf-msg-score Error in GetChecklist with Artifact id {0}. Message: {1}",
                    id, ex.Message));
                throw;
            }
        }

    }
}
