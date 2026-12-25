using System.Text;
using System.Text.Json;
using CourseRegistration.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

var rabbitMqHostName = Environment.GetEnvironmentVariable("RabbitMq_HostName") ?? "localhost";

var factory = new ConnectionFactory
{
    HostName = rabbitMqHostName,
    AutomaticRecoveryEnabled = true,
    NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
};

await using var connection = await factory.CreateConnectionAsync();
await using var channel = await connection.CreateChannelAsync();

await channel.QueueDeclareAsync(
    queue: MessagingNames.RegistrationQueue,
    durable: true,
    exclusive: false,
    autoDelete: false,
    arguments: null);

await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false);

var consumer = new AsyncEventingBasicConsumer(channel);
consumer.ReceivedAsync += async (_, eventArgs) =>
{
    RegistrationJobMessage? job;
    try
    {
        var json = Encoding.UTF8.GetString(eventArgs.Body.Span);
        job = JsonSerializer.Deserialize<RegistrationJobMessage>(json);
    }
    catch (JsonException)
    {
        job = null;
    }

    if (job is null || string.IsNullOrWhiteSpace(job.StudentId) || job.CourseId <= 0)
    {
        Console.WriteLine("Thong diep loi JSON hoac thieu du lieu -> NACK (requeue: false)");
        await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
        return;
    }

    Console.WriteLine(
        $"Nhan job {job.JobId}, student={job.StudentId}, courseId={job.CourseId}, " +
        $"priority={job.Priority}, redelivered={eventArgs.Redelivered}, pid={Environment.ProcessId}");

    await Task.Delay(TimeSpan.FromSeconds(2));

    Console.WriteLine(
        $"Da xu ly job {job.JobId}: xac nhan phieu dang ky cho {job.StudentId} (courseId={job.CourseId})");

    await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
};

await channel.BasicConsumeAsync(
    queue: MessagingNames.RegistrationQueue,
    autoAck: false,
    consumer: consumer);

Console.WriteLine("Registration.Worker dang lang nghe hang doi coursereg.registration.jobs.");
Console.WriteLine("Nhan Ctrl+C de dung worker.");
await Task.Delay(Timeout.InfiniteTimeSpan);