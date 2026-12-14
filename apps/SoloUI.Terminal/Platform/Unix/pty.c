#define _DEFAULT_SOURCE
#include <errno.h>
#include <fcntl.h>
#include <limits.h>
#include <poll.h>
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/ioctl.h>
#include <sys/wait.h>
#include <unistd.h>
#if defined(__APPLE__)
#include <util.h>
#else
#include <pty.h>
#endif

enum { DATA = 1, RESIZE = 2, STOP = 3, CAPACITY = 65536 };
enum { RELAY_DRAINED, RELAY_CLOSED, RELAY_FAILED };

struct buffer {
    size_t read, used;
    unsigned char bytes[CAPACITY];
};

struct request {
    struct buffer data;
    unsigned char header[5];
    size_t used;
    uint32_t size;
};

struct leader {
    pid_t pid;
    int status;
    int exited;
    int reports;
};

static volatile sig_atomic_t child_wake = -1;

static void notify_child(int signal_number)
{
    (void)signal_number;
    int saved = errno;
    unsigned char ready = 1;
    if (child_wake >= 0) {
        while (write((int)child_wake, &ready, sizeof ready) < 0 && errno == EINTR) { }
    }
    errno = saved;
}

static int dimension(const char *text, unsigned short *value)
{
    char *end;
    errno = 0;
    unsigned long result = strtoul(text, &end, 10);
    if (errno || text == end || *end || !result || result > USHRT_MAX)
        return -1;
    *value = (unsigned short)result;
    return 0;
}

static int nonblocking(int fd)
{
    int flags = fcntl(fd, F_GETFL);
    return flags < 0 ? flags : fcntl(fd, F_SETFL, flags | O_NONBLOCK);
}

static int watch_child(int wake[2])
{
    if (pipe(wake) < 0 || nonblocking(wake[1]) < 0)
        return -1;
    child_wake = wake[1];
    struct sigaction action = { .sa_handler = notify_child, .sa_flags = SA_NOCLDSTOP };
    sigemptyset(&action.sa_mask);
    return sigaction(SIGCHLD, &action, NULL);
}

static int exit_code(int status)
{
    return WIFEXITED(status) ? WEXITSTATUS(status) : 128 + WTERMSIG(status);
}

static int reap_leader(struct leader *leader, int options)
{
    if (leader->exited)
        return 0;
    pid_t result;
    do {
        result = waitpid(leader->pid, &leader->status, options);
    } while (result < 0 && errno == EINTR);
    if (result == leader->pid) {
        leader->exited = 1;
        if (leader->reports) {
            fprintf(stderr, "%d\n", exit_code(leader->status));
            fflush(stderr);
        }
    }
    return result < 0 ? -1 : 0;
}

static uint32_t size_from(const unsigned char *bytes)
{
    return (uint32_t)bytes[0] | (uint32_t)bytes[1] << 8 |
           (uint32_t)bytes[2] << 16 | (uint32_t)bytes[3] << 24;
}

static int retry(void)
{
    return errno == EINTR || errno == EAGAIN || errno == EWOULDBLOCK;
}

static int read_piece(int fd, unsigned char *bytes, size_t *used, size_t total)
{
    if (*used == total)
        return 1;
    ssize_t count = read(fd, bytes + *used, total - *used);
    if (count < 0)
        return retry() ? 0 : -1;
    if (count == 0)
        return -1;
    *used += (size_t)count;
    return *used == total;
}

static int read_request(struct request *input, int terminal)
{
    int header = read_piece(STDIN_FILENO, input->header, &input->used, sizeof input->header);
    if (header <= 0)
        return header;

    input->size = size_from(input->header + 1);
    if (input->size > sizeof input->data.bytes)
        return -1;
    int payload = read_piece(STDIN_FILENO, input->data.bytes, &input->data.used, input->size);
    if (payload <= 0)
        return payload;

    switch (input->header[0]) {
    case DATA:
        break;
    case RESIZE: {
        const unsigned char *bytes = input->data.bytes;
        if (input->size != 4)
            return -1;
        struct winsize size = {
            .ws_col = (unsigned short)(bytes[0] | bytes[1] << 8),
            .ws_row = (unsigned short)(bytes[2] | bytes[3] << 8),
        };
        if (!size.ws_col || !size.ws_row || ioctl(terminal, TIOCSWINSZ, &size) < 0)
            return -1;
        input->data.used = 0;
        break;
    }
    case STOP:
        return -1;
    default:
        return -1;
    }
    input->used = 0;
    return 1;
}

static int write_buffer(int fd, struct buffer *buffer)
{
    ssize_t count = write(fd, buffer->bytes + buffer->read, buffer->used - buffer->read);
    if (count < 0)
        return retry() ? 0 : -1;
    buffer->read += (size_t)count;
    if (buffer->read == buffer->used)
        buffer->read = buffer->used = 0;
    return 0;
}

static int read_output(int terminal, struct buffer *output, short events)
{
    ssize_t count = read(terminal, output->bytes, sizeof output->bytes);
    if (count > 0) {
        output->used = (size_t)count;
        return 0;
    }
    if (count == 0 || (errno == EIO && (events & POLLHUP)))
        return 1;
    return retry() ? 0 : -1;
}

static int relay(int terminal, int wake, struct leader *leader)
{
    struct buffer output = {0};
    struct request input = {0};
    int terminal_done = 0;
    while (!terminal_done || output.used) {
        struct pollfd streams[] = {
            { .fd = STDIN_FILENO, .events = leader->exited || (input.used == 0 && input.data.used) ? 0 : POLLIN },
            { .fd = terminal_done ? -1 : terminal, .events = (output.used ? 0 : POLLIN) |
                (!leader->exited && input.used == 0 && input.data.used ? POLLOUT : 0) },
            { .fd = STDOUT_FILENO, .events = output.used ? POLLOUT : 0 },
            { .fd = leader->exited ? -1 : wake, .events = POLLIN },
        };
        int ready = poll(streams, 4, -1);
        if (ready < 0) {
            if (retry())
                continue;
            return RELAY_FAILED;
        }
        if (streams[3].revents & POLLIN) {
            unsigned char notifications[32];
            if (read(wake, notifications, sizeof notifications) < 0 && !retry())
                return RELAY_FAILED;
            if (reap_leader(leader, WNOHANG) < 0)
                return RELAY_FAILED;
        }
        if ((streams[1].revents | streams[2].revents) & POLLNVAL)
            return RELAY_FAILED;
        if (streams[2].revents & (POLLERR | POLLHUP))
            return RELAY_CLOSED;
        if (streams[2].revents & POLLOUT && write_buffer(STDOUT_FILENO, &output) < 0)
            return RELAY_CLOSED;
        short terminal_events = streams[1].revents;
        if (terminal_events & (POLLIN | POLLHUP | POLLERR) && !output.used) {
            int state = read_output(terminal, &output, terminal_events);
            if (state < 0)
                return RELAY_FAILED;
            terminal_done = state > 0;
        }
        if (!leader->exited && !(terminal_events & POLLHUP) && terminal_events & POLLOUT &&
            write_buffer(terminal, &input.data) < 0)
            return RELAY_FAILED;
        if (leader->exited && streams[0].revents & (POLLHUP | POLLERR | POLLNVAL))
            return RELAY_CLOSED;
        if (!leader->exited && !terminal_done && !(input.used == 0 && input.data.used) &&
            streams[0].revents & (POLLIN | POLLHUP | POLLERR) && read_request(&input, terminal) < 0)
            return RELAY_CLOSED;
    }
    return RELAY_DRAINED;
}

static void execute(const char *executable, char **arguments)
{
    if (strchr(executable, '/')) {
        execv(executable, arguments);
        return;
    }
    const char *path = getenv("PATH");
    if (!path)
        path = "/usr/bin:/bin";
    size_t name_length = strlen(executable);
    int denied = 0;
    for (;;) {
        const char *end = strchr(path, ':');
        size_t length = end ? (size_t)(end - path) : strlen(path);
        char *candidate = malloc(length + name_length + 2);
        if (!candidate)
            return;
        memcpy(candidate, path, length);
        if (length)
            candidate[length++] = '/';
        memcpy(candidate + length, executable, name_length + 1);
        execv(candidate, arguments);
        int error = errno;
        free(candidate);
        if (error == EACCES)
            denied = 1;
        else if (error != ENOENT && error != ENOTDIR) {
            errno = error;
            return;
        }
        if (!end)
            break;
        path = end + 1;
    }
    errno = denied ? EACCES : ENOENT;
}

int main(int argc, char **argv)
{
    struct leader leader = {0};
    int wake[2] = {-1, -1};
    if (argc > 1 && !strcmp(argv[1], "--lifecycle")) {
        leader.reports = 1;
        --argc;
        ++argv;
    }
    struct winsize size = {0};
    if (argc < 4 || dimension(argv[1], &size.ws_col) || dimension(argv[2], &size.ws_row)) {
        fputs("Usage: soloui-pty columns rows executable [argument...]\n", stderr);
        return 64;
    }
    int startup[2];
    if (pipe(startup) < 0 || fcntl(startup[1], F_SETFD, FD_CLOEXEC) < 0) {
        perror("PTY startup pipe");
        return 71;
    }
    if (leader.reports && watch_child(wake) < 0) {
        perror("PTY leader notification");
        return 71;
    }
    int terminal;
    pid_t child = forkpty(&terminal, NULL, NULL, &size);
    if (child < 0) {
        perror("forkpty");
        return 71;
    }
    if (child == 0) {
        if (leader.reports) {
            child_wake = -1;
            close(wake[0]);
            close(wake[1]);
        }
        close(startup[0]);
        execute(argv[3], argv + 3);
        int error = errno;
        while (write(startup[1], &error, sizeof error) < 0 && errno == EINTR) { }
        _exit(127);
    }
    close(startup[1]);
    int error;
    ssize_t count;
    do {
        count = read(startup[0], &error, sizeof error);
    } while (count < 0 && errno == EINTR);
    close(startup[0]);
    if (count != 0) {
        if (count == (ssize_t)sizeof error)
            fprintf(stderr, "%s: %s\n", argv[3], strerror(error));
        else
            fputs("Could not read the PTY startup result.\n", stderr);
        close(terminal);
        while (waitpid(child, NULL, 0) < 0 && errno == EINTR) { }
        return 127;
    }
    signal(SIGPIPE, SIG_IGN);
    // Child output travels only through the PTY. The opt-in helper channel reports exec and leader exit.
    if (nonblocking(terminal) < 0 || nonblocking(STDIN_FILENO) < 0 || nonblocking(STDOUT_FILENO) < 0) {
        perror("PTY nonblocking I/O");
        close(terminal);
        while (waitpid(child, NULL, 0) < 0 && errno == EINTR) { }
        return 71;
    }
    if (leader.reports) {
        fputs("ready\n", stderr);
        fflush(stderr);
    } else {
        close(STDERR_FILENO);
    }
    leader.pid = child;
    int result = relay(terminal, wake[0], &leader);
    if (leader.reports && result != RELAY_DRAINED) {
        fputs(result == RELAY_FAILED ? "PTY terminal relay failed.\n" : "PTY terminal relay closed early.\n", stderr);
        fflush(stderr);
        leader.reports = 0;
    }
    close(terminal);
    if (reap_leader(&leader, 0) < 0)
        return 71;
    if (leader.reports)
        fputs("drained\n", stderr);
    if (result == RELAY_FAILED)
        return 71;
    return exit_code(leader.status);
}
