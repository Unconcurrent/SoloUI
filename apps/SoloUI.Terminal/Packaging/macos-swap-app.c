#define _DARWIN_C_SOURCE
#include <errno.h>
#include <fcntl.h>
#include <libproc.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/file.h>
#include <unistd.h>

// swap-app FIRST SECOND exchanges two paths atomically.
// swap-app --executable PID prints the kernel's path of that process's executable.
int main(int argc, char **argv)
{
    if (argc >= 4 && strcmp(argv[1], "--with-lock") == 0)
    {
        int descriptor = open(argv[2], O_CREAT | O_RDWR, 0600);
        if (descriptor < 0 || flock(descriptor, LOCK_EX | LOCK_NB) != 0)
        {
            if (descriptor >= 0) close(descriptor);
            return 1;
        }
        // The shell takes over outside the retiring bundle while retaining the same native writer claim.
        execv(argv[3], argv + 3);
        close(descriptor);
        return 1;
    }
    if (argc == 3 && strcmp(argv[1], "--executable") == 0)
    {
        char *end = NULL;
        errno = 0;
        long pid = strtol(argv[2], &end, 10);
        if (errno != 0 || end == argv[2] || *end != '\0' || pid <= 0 || pid > 0x7fffffffL)
        {
            return 2;
        }
        char path[PROC_PIDPATHINFO_MAXSIZE];
        if (proc_pidpath((int)pid, path, sizeof path) <= 0)
        {
            return 1;
        }
        printf("%s\n", path);
        return 0;
    }
    if (argc != 3)
    {
        return 2;
    }
    if (renamex_np(argv[1], argv[2], RENAME_SWAP) != 0)
    {
        perror("soloterm installer: exchange Applications entry");
        return 1;
    }
    return 0;
}
