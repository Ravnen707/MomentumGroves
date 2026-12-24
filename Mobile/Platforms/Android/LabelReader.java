package dk.momentumgroves.scanning;

import android.graphics.Bitmap;
import android.graphics.Rect;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.view.View;
import androidx.camera.view.PreviewView;
import com.google.android.gms.tasks.Tasks;
import com.google.mlkit.vision.common.InputImage;
import com.google.mlkit.vision.text.Text;
import com.google.mlkit.vision.text.TextRecognition;
import com.google.mlkit.vision.text.TextRecognizer;
import com.google.mlkit.vision.text.latin.TextRecognizerOptions;

/** Reads a single upright preview frame on a worker thread. */
public final class LabelReader {
    /** Keep the preview in the same composition layer as the MAUI controls. */
    public static void configure(View view) {
        ((PreviewView) view).setImplementationMode(PreviewView.ImplementationMode.COMPATIBLE);
    }

    /** Expand foreshortened edges of a centred cylindrical panel without cropping its headings. */
    private static Bitmap flatten(Bitmap frame) {
        int columns = 48;
        int width = Math.min(2048, Math.round(frame.getWidth() * 1.25f));
        int height = frame.getHeight();
        Bitmap output = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
        float[] vertices = new float[(columns + 1) * 4];
        int index = 0;
        for (int row = 0; row <= 1; row++) {
            for (int i = 0; i <= columns; i++) {
                double position = 2.0 * i / columns - 1;
                double angle = Math.asin(position * 0.9) / Math.asin(0.9);
                vertices[index++] = (float) ((1 + angle) * width / 2);
                vertices[index++] = row * height;
            }
        }
        new Canvas(output).drawBitmapMesh(frame, columns, 1, vertices, 0, null, 0,
                new Paint(Paint.FILTER_BITMAP_FLAG));
        return output;
    }

    /** Returns word boxes in preview pixels, independent of ML Kit's block order. */
    public static String recognize(Bitmap frame, boolean curved) throws Exception {
        TextRecognizer reader = TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS);
        Bitmap input = frame;
        try {
            if (curved) {
                input = flatten(frame);
            }
            Text result = Tasks.await(reader.process(InputImage.fromBitmap(input, 0)));
            StringBuilder words = new StringBuilder();
            for (Text.TextBlock block : result.getTextBlocks()) {
                for (Text.Line line : block.getLines()) {
                    appendLine(words, line);
                }
            }
            return words.toString();
        } finally {
            reader.close();
            if (input != frame) {
                input.recycle();
            }
        }
    }

    /** Separates coordinates from recognized text without retaining the source image. */
    private static void appendLine(StringBuilder words, Text.Line line) {
        for (Text.Element word : line.getElements()) {
            Rect box = word.getBoundingBox();
            if (box != null && !box.isEmpty()) {
                words.append(box.left).append('\t').append(box.right).append('\t')
                     .append(box.centerY()).append('\t').append(box.height()).append('\t')
                     .append(word.getText().replace('\n', ' ').replace('\t', ' ')).append('\n');
            }
        }
    }
}
