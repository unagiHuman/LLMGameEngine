int code = MeatProgram.Run(args); while (MeatProgram.Next is { } next) { MeatProgram.Next = null; code = MeatProgram.Run([next, .. args.Skip(1)]); } return code;
