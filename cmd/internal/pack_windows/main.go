// Command pack_windows joins the launcher and the published app into one executable:
// pack_windows LAUNCHER APP_DIRECTORY OUTPUT.
package main

import (
	"log"
	"os"

	"github.com/nekohasekai/open-screen-sharing/internal/bundle"
)

func main() {
	if len(os.Args) != 4 {
		log.Fatal("usage: pack_windows LAUNCHER APP_DIRECTORY OUTPUT")
	}
	launcher, err := os.ReadFile(os.Args[1])
	if err != nil {
		log.Fatal(err)
	}
	output, err := os.Create(os.Args[3])
	if err != nil {
		log.Fatal(err)
	}
	err = bundle.AppendPayload(output, launcher, os.Args[2])
	if err != nil {
		log.Fatal(err)
	}
	err = output.Close()
	if err != nil {
		log.Fatal(err)
	}
}
