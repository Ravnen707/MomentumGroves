# FoodScannerPage resolves this entry point by its Java name and signature.
-keep class dk.momentumgroves.scanning.LabelReader {
    public static void configure(android.view.View);
    public static java.lang.String recognize(android.graphics.Bitmap, boolean);
}
